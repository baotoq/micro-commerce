"""What Admins do with Categories.

Three rules need more than one row: only a Category without children holds Products, so one that holds Products gets no
children, and only an empty one is deleted. Whoever depends on such a rule locks the Category's row first. So they run
one after another, and each sees what the other did.
"""

from psycopg.errors import UniqueViolation
from sqlalchemy import exists, select
from sqlalchemy.exc import IntegrityError
from sqlalchemy.ext.asyncio import AsyncSession

from catalog.database import SIBLING_NAME, categories, products
from catalog.domain import Category, CategoryId
from catalog.problems import Problem, conflict, invalid, not_found


async def get(session: AsyncSession, category_id: CategoryId) -> Category:
    category = await session.get(Category, category_id)
    if category is None:
        raise not_found()
    return category


async def create(session: AsyncSession, name: str, parent_id: CategoryId | None) -> Category:
    category = Category(name, parent_id)
    if parent_id is not None:
        if await _lock(session, parent_id) is None:
            raise invalid({"parentId": ["parentId must be an existing Category."]})
        if await _holds_products(session, parent_id):
            raise _has_products()
    session.add(category)
    await _save(session)
    return category


async def rename(session: AsyncSession, category_id: CategoryId, name: str) -> Category:
    category = await get(session, category_id)
    category.rename(name)
    await _save(session)
    return category


async def delete(session: AsyncSession, category_id: CategoryId) -> None:
    category = await _lock(session, category_id)
    if category is None:
        raise not_found()
    if await _has_children(session, category_id):
        raise conflict("category-has-children", "This Category has child Categories.")
    if await _holds_products(session, category_id):
        raise _has_products()
    await session.delete(category)
    await session.commit()


async def require_leaf(session: AsyncSession, category_id: CategoryId) -> None:
    """Keeps the Category free of children until the transaction ends."""
    if await _lock(session, category_id) is None or await _has_children(session, category_id):
        raise invalid({"categoryId": ["categoryId must be an existing Category without child Categories."]})


async def _lock(session: AsyncSession, category_id: CategoryId) -> Category | None:
    return await session.scalar(select(Category).where(categories.c.id == category_id).with_for_update())


async def _has_children(session: AsyncSession, category_id: CategoryId) -> bool:
    return bool(await session.scalar(select(exists().where(categories.c.parent_id == category_id))))


async def _holds_products(session: AsyncSession, category_id: CategoryId) -> bool:
    return bool(await session.scalar(select(exists().where(products.c.category_id == category_id))))


async def _save(session: AsyncSession) -> None:
    try:
        await session.commit()
    except IntegrityError as error:
        if isinstance(error.orig, UniqueViolation) and error.orig.diag.constraint_name == SIBLING_NAME:
            raise conflict("category-name-taken", "Another Category here has that name.") from error
        raise


def _has_products() -> Problem:
    return conflict("category-has-products", "This Category holds Products.")
