"""What people read: lists, search, the Category tree and recommendations."""

from collections.abc import Sequence
from dataclasses import dataclass
from datetime import datetime
from typing import Any
from uuid import UUID

from sqlalchemy import ColumnElement, Float, Result, Select, case, func, or_, select
from sqlalchemy.ext.asyncio import AsyncSession

from catalog.database import categories, meanings, products
from catalog.domain import CategoryId, Product, ProductId, ProductStatus

MAX_PAGE_SIZE = 100
MAX_RECOMMENDATIONS = 4

# From trying EmbeddingGemma on Vietnamese questions about English Products. Even unrelated texts score about 0.2.
MIN_SIMILARITY = 0.28
MIN_SHARE_OF_BEST = 0.7
"""How near a Product must be, compared with the nearest one."""

NEWEST_FIRST = products.c.created_at.desc(), products.c.id.desc()


@dataclass(frozen=True)
class Card:
    """A Product in a list."""

    id: UUID
    name: str
    category_id: UUID
    status: ProductStatus
    price: int
    cover_image_id: UUID | None
    created_at: datetime


@dataclass(frozen=True)
class Meaning:
    """What a visitor is looking for, as the model sees it."""

    model: str
    embedding: list[float]


@dataclass(frozen=True)
class Wanted:
    """What a visitor typed. Without its meaning, only its words count."""

    text: str
    meaning: Meaning | None


_card: Select[Any] = select(
    products.c.id,
    products.c.name,
    products.c.category_id,
    products.c.status,
    products.c.price,
    products.c.image_ids[1].label("cover_image_id"),
    products.c.created_at,
)


def published() -> ColumnElement[bool]:
    """What visitors may see. The rule is here, and only here."""
    return products.c.status == ProductStatus.PUBLISHED


@dataclass(frozen=True)
class Page:
    items: list[Card]
    total_count: int


@dataclass(frozen=True)
class Node:
    id: UUID
    name: str
    children: list[Node]


async def search(
    session: AsyncSession, wanted: Wanted | None, category_id: CategoryId | None, page: int, page_size: int
) -> Page:
    """Published Products that have every word of the text, best match first. Then those that mean something like it,
    nearest first. If nothing is wanted, the newest first.
    """
    visible = published()
    if category_id is not None:
        visible &= products.c.category_id.in_(_with_descendants(category_id))
    query = _card.where(visible)
    if wanted:
        # English drops common words such as "but", which may stand for "bút". So words also count as they were typed.
        stems = func.websearch_to_tsquery("english", wanted.text)
        as_typed = func.websearch_to_tsquery("simple", wanted.text)
        has_words = products.c.search.op("@@", is_comparison=True)(stems.op("||")(as_typed))
        rank = func.ts_rank(products.c.search, stems) + func.ts_rank(products.c.search, as_typed)
        if wanted.meaning is None:
            query = query.where(has_words).order_by(rank.desc())
        else:
            query = _add_near(query, visible, has_words, rank, wanted.meaning)
    return await _page(session, query, page, page_size)


def _add_near(
    query: Select[Any], visible: ColumnElement[bool], has_words: ColumnElement[bool], rank: Any, meaning: Meaning
) -> Select[Any]:
    # <=> is the cosine distance: 0 for the same direction, 1 for nothing in common.
    distance = meanings.c.embedding.op("<=>", return_type=Float)(meaning.embedding)
    near = (
        select(meanings.c.product_id, (1 - distance).label("similarity"))
        .join(products, products.c.id == meanings.c.product_id)
        .where(visible, meanings.c.model == meaning.model)
        .cte("near")
    )
    best = select(func.max(near.c.similarity)).scalar_subquery()
    is_near = near.c.similarity >= func.greatest(MIN_SIMILARITY, MIN_SHARE_OF_BEST * best)
    return (
        query.outerjoin(near, near.c.product_id == products.c.id)
        .where(or_(has_words, is_near))
        .order_by(case((has_words, rank), else_=-1).desc(), near.c.similarity.desc().nulls_last())
    )


async def everything(session: AsyncSession, page: int, page_size: int) -> Page:
    """Every Product in every status, for Admins."""
    return await _page(session, _card, page, page_size)


async def find_published(session: AsyncSession, product_id: ProductId) -> tuple[Product, str] | None:
    """The Product and the name of its Category."""
    row = (
        await session.execute(
            select(Product, categories.c.name)
            .join(categories, categories.c.id == products.c.category_id)
            .where(products.c.id == product_id, published())
        )
    ).first()
    return None if row is None else (row[0], row[1])


async def find_many_published(session: AsyncSession, product_ids: Sequence[ProductId]) -> list[Card]:
    return _cards(await session.execute(_card.where(products.c.id.in_(product_ids), published())))


async def recommend(session: AsyncSession, product_id: ProductId) -> list[Card]:
    """The newest other Published Products of its Category."""
    category = select(products.c.category_id).where(products.c.id == product_id, published()).scalar_subquery()
    query = _card.where(products.c.category_id == category, products.c.id != product_id, published())
    return _cards(await session.execute(query.order_by(*NEWEST_FIRST).limit(MAX_RECOMMENDATIONS)))


async def category_tree(session: AsyncSession) -> list[Node]:
    """The whole tree, siblings by name. Admins keep it small, so it is read whole."""
    children: dict[UUID | None, list[Node]] = {None: []}
    rows = (
        await session.execute(
            select(categories.c.id, categories.c.name, categories.c.parent_id).order_by(categories.c.name_key)
        )
    ).all()
    for row in rows:
        children[row.id] = []
    for row in rows:
        children[row.parent_id].append(Node(row.id, row.name, children[row.id]))
    return children[None]


def _with_descendants(root: CategoryId) -> Select[tuple[UUID]]:
    tree = select(categories.c.id).where(categories.c.id == root).cte("tree", recursive=True)
    tree = tree.union_all(select(categories.c.id).join(tree, categories.c.parent_id == tree.c.id))
    return select(tree.c.id)


async def _page(session: AsyncSession, query: Select[Any], page: int, page_size: int) -> Page:
    total = await session.scalar(select(func.count()).select_from(query.order_by(None).subquery()))
    rows = await session.execute(query.order_by(*NEWEST_FIRST).offset((page - 1) * page_size).limit(page_size))
    return Page(_cards(rows), total or 0)


def _cards(rows: Result[Any]) -> list[Card]:
    return [Card(**row) for row in rows.mappings()]
