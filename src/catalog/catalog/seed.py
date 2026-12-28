from sqlalchemy import exists, select

from catalog.database import Sessions
from catalog.domain import Category

STARTER_TREE: dict[str, dict[str, list[str]]] = {
    "Fashion": {"Men": ["T-Shirts", "Shirts"], "Women": ["Dresses", "Tops"]},
    "Home": {"Kitchen": [], "Bedding": []},
    "Electronics": {"Phones": [], "Laptops": []},
}


async def seed_categories(sessions: Sessions) -> None:
    """Gives an empty shop a few Categories, so that it can be tried without setting it up."""
    async with sessions.begin() as session:
        if await session.scalar(select(exists(select(Category)))):
            return
        for name, children in STARTER_TREE.items():
            top = Category(name)
            session.add(top)
            for child_name, grandchildren in children.items():
                # Parents first: a Category doesn't tell SQLAlchemy that it needs its parent's row.
                await session.flush()
                child = Category(child_name, top.id)
                session.add(child)
                await session.flush()
                session.add_all(Category(grandchild, child.id) for grandchild in grandchildren)
