"""How the domain is stored. The domain's classes don't know it: SQLAlchemy maps them from here."""

from collections.abc import Callable
from pathlib import Path
from typing import Any

from alembic import command
from alembic.config import Config as AlembicConfig
from sqlalchemy import (
    ARRAY,
    BigInteger,
    Column,
    Computed,
    DateTime,
    Enum,
    ForeignKey,
    Index,
    Integer,
    String,
    Table,
    Uuid,
)
from sqlalchemy.dialects.postgresql import TSVECTOR
from sqlalchemy.ext.asyncio import AsyncEngine, AsyncSession, async_sessionmaker, create_async_engine
from sqlalchemy.orm import registry
from sqlalchemy.types import UserDefinedType

from catalog.domain import MAX_CATEGORY_NAME, MAX_DESCRIPTION, MAX_NAME, Category, Product, ProductStatus

mapper_registry = registry()
metadata = mapper_registry.metadata

EMBEDDING_SIZE = 768
"""How many numbers the model gives for a text."""

SIBLING_NAME = "ix_categories_parent_id_name_key"


class HalfVector(UserDefinedType[list[float]]):
    """pgvector's halfvec: numbers of two bytes each, which is all that comparing them needs."""

    cache_ok = True
    render_bind_cast = True

    def __init__(self, size: int) -> None:
        self.size = size

    def get_col_spec(self, **_: Any) -> str:
        return f"halfvec({self.size})"

    def bind_processor(self, dialect: Any) -> Callable[[list[float] | None], str | None]:
        return lambda value: None if value is None else str(value)


categories = Table(
    "categories",
    metadata,
    Column("id", Uuid, primary_key=True),
    Column("name", String(MAX_CATEGORY_NAME), nullable=False),
    # Longer than the name: without letter case, "ß" is "ss".
    Column("name_key", String(3 * MAX_CATEGORY_NAME), nullable=False),
    Column("parent_id", Uuid, ForeignKey("categories.id")),
    # Nulls are the same here, because top-level Categories are siblings too.
    Index(SIBLING_NAME, "parent_id", "name_key", unique=True, postgresql_nulls_not_distinct=True),
)

products = Table(
    "products",
    metadata,
    Column("id", Uuid, primary_key=True),
    Column("name", String(MAX_NAME), nullable=False),
    Column("description", String(MAX_DESCRIPTION)),
    Column("category_id", Uuid, ForeignKey("categories.id"), nullable=False),
    Column("price", BigInteger, nullable=False),
    Column(
        "status",
        Enum(ProductStatus, native_enum=False, length=16, values_callable=lambda statuses: [s.value for s in statuses]),
        nullable=False,
    ),
    Column("image_ids", ARRAY(Uuid), nullable=False),
    Column("created_at", DateTime(timezone=True), nullable=False),
    Column("version", Integer, nullable=False),
    # Each word is there twice: as its English stem, and as it is but without its accents, so that "ao" finds "áo".
    # A word in the name counts for more than one in the description.
    Column(
        "search",
        TSVECTOR,
        Computed(
            "setweight(to_tsvector('english', normalize(name)), 'A') || "
            "setweight(to_tsvector('unaccented', normalize(name)), 'A') || "
            "setweight(to_tsvector('english', normalize(coalesce(description, ''))), 'B') || "
            "setweight(to_tsvector('unaccented', normalize(coalesce(description, ''))), 'B')",
            persisted=True,
        ),
        nullable=False,
    ),
    Index("ix_products_created_at_id", "created_at", "id"),
    Index("ix_products_category_id_created_at_id", "category_id", "created_at", "id"),
    Index("ix_products_search", "search", postgresql_using="gin"),
)

# What each Product means, as a model sees it. It is derived from the Product, and made after it (meaning.py).
meanings = Table(
    "meanings",
    metadata,
    Column("product_id", Uuid, ForeignKey("products.id", ondelete="CASCADE"), primary_key=True),
    # Embeddings of different models can't be compared.
    Column("model", String(200), nullable=False),
    # The hash of the text that it was made from. Once the Product says something else, it is out of date.
    Column("text_hash", String(32), nullable=False),
    # No index: comparing all of them is exact, and fast enough for one shop (038 FR-010).
    Column("embedding", HalfVector(EMBEDDING_SIZE), nullable=False),
)

mapper_registry.map_imperatively(Category, categories)
mapper_registry.map_imperatively(
    Product,
    products,
    exclude_properties=["search"],
    # The Product raises its version itself. A save that finds another one in the database fails.
    version_id_col=products.c.version,
    version_id_generator=False,
)

type Sessions = async_sessionmaker[AsyncSession]


def connect(url: str) -> tuple[AsyncEngine, Sessions]:
    # An error of the database ends up in the logs and the trace. Its parameters may be what a visitor searched for.
    engine = create_async_engine(url, pool_pre_ping=True, hide_parameters=True)
    return engine, async_sessionmaker(engine, expire_on_commit=False)


def migrations(url: str) -> AlembicConfig:
    config = AlembicConfig()
    config.set_main_option("script_location", str(Path(__file__).parent / "migrations"))
    config.attributes["url"] = url
    return config


def migrate(url: str) -> None:
    """Brings the tables up to date. It waits for the database, so it runs in a worker thread."""
    command.upgrade(migrations(url), "head")
