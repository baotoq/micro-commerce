"""How the domain is stored. The domain's classes don't know it: SQLAlchemy maps them from here."""

from pathlib import Path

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

from catalog.domain import MAX_CATEGORY_NAME, MAX_DESCRIPTION, MAX_NAME, Category, Product, ProductStatus

mapper_registry = registry()
metadata = mapper_registry.metadata

SIBLING_NAME = "ix_categories_parent_id_name_key"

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
    # A word in the name counts for more than one in the description.
    Column(
        "search",
        TSVECTOR,
        Computed(
            "setweight(to_tsvector('english', name), 'A') || "
            "setweight(to_tsvector('english', coalesce(description, '')), 'B')",
            persisted=True,
        ),
        nullable=False,
    ),
    Index("ix_products_created_at_id", "created_at", "id"),
    Index("ix_products_category_id_created_at_id", "category_id", "created_at", "id"),
    Index("ix_products_search", "search", postgresql_using="gin"),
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
    engine = create_async_engine(url, pool_pre_ping=True)
    return engine, async_sessionmaker(engine, expire_on_commit=False)


def migrations(url: str) -> AlembicConfig:
    config = AlembicConfig()
    config.set_main_option("script_location", str(Path(__file__).parent / "migrations"))
    config.attributes["url"] = url
    return config


def migrate(url: str) -> None:
    """Brings the tables up to date. It waits for the database, so it runs in a worker thread."""
    command.upgrade(migrations(url), "head")
