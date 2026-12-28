"""What people read: lists, search, the Category tree and recommendations."""

from collections.abc import Sequence
from dataclasses import dataclass
from datetime import datetime
from typing import Any
from uuid import UUID

from sqlalchemy import ColumnElement, Result, Select, func, select
from sqlalchemy.ext.asyncio import AsyncSession

from catalog.database import categories, products
from catalog.domain import CategoryId, Product, ProductId, ProductStatus

MAX_PAGE_SIZE = 100
MAX_RECOMMENDATIONS = 4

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
    session: AsyncSession, text: str | None, category_id: CategoryId | None, page: int, page_size: int
) -> Page:
    """Published Products that have every word of the text, best match first, or else the newest first."""
    query = _card.where(published())
    if category_id is not None:
        query = query.where(products.c.category_id.in_(_with_descendants(category_id)))
    if text and text.strip():
        words = func.websearch_to_tsquery("english", text)
        query = query.where(products.c.search.op("@@")(words)).order_by(func.ts_rank(products.c.search, words).desc())
    return await _page(session, query, page, page_size)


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
