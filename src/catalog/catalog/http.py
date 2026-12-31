"""What the web app calls. Under /api/shop everything is public; under /api/admin only an Admin gets in."""

from collections.abc import AsyncIterator
from datetime import datetime
from typing import Annotated
from unicodedata import normalize
from uuid import UUID

from fastapi import APIRouter, Depends, FastAPI, Header, Query, Request, Response
from fastapi.security import HTTPBearer
from opentelemetry.instrumentation.utils import suppress_instrumentation
from pydantic import AfterValidator, BaseModel, ConfigDict, StrictInt
from pydantic.alias_generators import to_camel
from sqlalchemy import text
from sqlalchemy.exc import SQLAlchemyError
from sqlalchemy.ext.asyncio import AsyncSession

from catalog import categories, products, storefront
from catalog.auth import admin_only
from catalog.database import Sessions
from catalog.domain import Category, CategoryId, ImageId, Product, ProductDetails, ProductId, ProductStatus
from catalog.flags import SEARCH_BY_MEANING, Flags
from catalog.meaning import Embeddings, Indexer
from catalog.problems import not_found, refusals


async def _open_session(request: Request) -> AsyncIterator[AsyncSession]:
    sessions: Sessions = request.app.state.sessions
    async with sessions() as session:
        yield session


async def _wanted(
    request: Request,
    query: Annotated[str | None, Query(max_length=200)] = None,
    visitor_id: Annotated[
        str | None,
        Header(max_length=64, description="Any text that stays the same for one browser. Feature flags go by it."),
    ] = None,
) -> storefront.Wanted | None:
    # Some keyboards type a letter and its accent apart. NFC makes one character of them.
    text = normalize("NFC", _without_nul(query)).strip() if query else ""
    if not text:
        return None
    embeddings: Embeddings | None = request.app.state.embeddings
    flags: Flags = request.app.state.flags
    # The flag only counts for searching. Products are always indexed, so turning it on works at once.
    if embeddings is None or not flags.is_on(SEARCH_BY_MEANING, visitor_id):
        return storefront.Wanted(text, None)
    return storefront.Wanted(text, await embeddings.of_search(text))


async def _index_afterwards(request: Request) -> AsyncIterator[None]:
    """After a Product was saved, its meaning is looked up again. The Admin doesn't wait for it."""
    yield
    indexer: Indexer | None = request.app.state.indexer
    if indexer:
        indexer.wake()


def _without_nul(value: str) -> str:
    # PostgreSQL refuses the NUL character.
    return value.replace("\0", " ")


Session = Annotated[AsyncSession, Depends(_open_session)]
PageNumber = Annotated[int, Query(ge=1, le=1_000_000)]
# A larger page is cut to the largest one.
PageSize = Annotated[
    int, Query(alias="pageSize", ge=1), AfterValidator(lambda size: min(size, storefront.MAX_PAGE_SIZE))
]
Version = Annotated[int, Query(ge=1, le=2**31 - 1)]


class Body(BaseModel):
    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True)


class CategoryNode(Body):
    id: UUID
    name: str
    children: list[CategoryNode]

    @classmethod
    def of(cls, node: storefront.Node) -> CategoryNode:
        return cls(id=node.id, name=node.name, children=[cls.of(child) for child in node.children])


class CategoryRef(Body):
    id: UUID
    name: str


class CategoryResponse(Body):
    id: UUID
    name: str
    parent_id: UUID | None

    @classmethod
    def of(cls, category: Category) -> CategoryResponse:
        return cls(id=category.id, name=category.name, parent_id=category.parent_id)


class ProductCard(Body):
    """A Product in the shop's lists."""

    id: UUID
    name: str
    category_id: UUID
    price: int
    cover_image_id: UUID | None

    @classmethod
    def of(cls, card: storefront.Card) -> ProductCard:
        return cls(
            id=card.id,
            name=card.name,
            category_id=card.category_id,
            price=card.price,
            cover_image_id=card.cover_image_id,
        )


class ProductDetail(Body):
    """A Product's page. Inventory knows how many there are."""

    id: UUID
    name: str
    description: str | None
    category: CategoryRef
    price: int
    image_ids: list[UUID]


class AdminProductSummary(ProductCard):
    status: ProductStatus
    created_at: datetime


class AdminProduct(Body):
    id: UUID
    name: str
    description: str | None
    category_id: UUID
    status: ProductStatus
    price: int
    image_ids: list[UUID]
    created_at: datetime
    version: int

    @classmethod
    def of(cls, product: Product) -> AdminProduct:
        return cls(
            id=product.id,
            name=product.name,
            description=product.description,
            category_id=product.category_id,
            status=product.status,
            price=product.price,
            image_ids=list[UUID](product.image_ids),
            created_at=product.created_at,
            version=product.version,
        )


class Listing[T](Body):
    items: list[T]
    page: int
    page_size: int
    total_count: int


class CategoryName(Body):
    name: str


class NewCategory(CategoryName):
    parent_id: UUID | None = None


class NewProduct(Body):
    name: str
    description: str | None = None
    category_id: UUID
    price: StrictInt

    def details(self) -> ProductDetails:
        return ProductDetails(self.name, self.description, CategoryId(self.category_id), self.price)


class Versioned(Body):
    version: StrictInt


class EditedProduct(NewProduct, Versioned):
    pass


class NewImage(Body):
    image_id: UUID


class ImageOrder(Versioned):
    image_ids: list[UUID]


INVALID = {400: "The request is invalid."}
CHANGED = "product-version-conflict"

health = APIRouter()
shop = APIRouter(prefix="/api/shop", tags=["Shop"], responses=refusals({}))
admin = APIRouter(
    prefix="/api/admin",
    tags=["Admin"],
    # The second one only tells openapi.yaml how to sign in.
    dependencies=[Depends(admin_only), Depends(HTTPBearer(auto_error=False, bearerFormat="JWT"))],
    responses=refusals(
        INVALID
        | {401: "Not signed in.", 403: "Not an Admin.", 503: "sign-in-unavailable: the token can't be checked now."}
    ),
)


def add_routes(app: FastAPI) -> None:
    for router in (health, shop, admin):
        app.include_router(router)


@health.get("/health", include_in_schema=False)
async def is_healthy(session: Session) -> Response:
    try:
        # It runs every few seconds, and would be a trace of its own each time.
        with suppress_instrumentation():
            await session.execute(text("SELECT 1"))
    except SQLAlchemyError:
        return Response(status_code=503)
    return Response(status_code=200)


@shop.get("/categories")
async def category_tree(session: Session) -> list[CategoryNode]:
    return [CategoryNode.of(node) for node in await storefront.category_tree(session)]


@shop.get("/products", responses=refusals(INVALID))
async def list_products(
    session: Session,
    wanted: Annotated[storefront.Wanted | None, Depends(_wanted)],
    category_id: Annotated[UUID | None, Query(alias="categoryId")] = None,
    page: PageNumber = 1,
    page_size: PageSize = 20,
) -> Listing[ProductCard]:
    found = await storefront.search(
        session,
        wanted,
        CategoryId(category_id) if category_id else None,
        page,
        page_size,
    )
    return Listing(
        items=[ProductCard.of(c) for c in found.items], page=page, page_size=page_size, total_count=found.total_count
    )


@shop.get("/products/{product_id}", responses=refusals(INVALID | {404: "Visitors can't see this Product."}))
async def show_product(session: Session, product_id: UUID) -> ProductDetail:
    found = await storefront.find_published(session, ProductId(product_id))
    if found is None:
        raise not_found()
    product, category_name = found
    return ProductDetail(
        id=product.id,
        name=product.name,
        description=product.description,
        category=CategoryRef(id=product.category_id, name=category_name),
        price=product.price,
        image_ids=list[UUID](product.image_ids),
    )


@shop.get("/products/{product_id}/recommendations", responses=refusals(INVALID))
async def recommend(session: Session, product_id: UUID) -> list[ProductCard]:
    return [ProductCard.of(card) for card in await storefront.recommend(session, ProductId(product_id))]


@admin.post("/categories", status_code=201, responses=refusals({409: "category-name-taken or category-has-products"}))
async def create_category(session: Session, body: NewCategory) -> CategoryResponse:
    parent_id = CategoryId(body.parent_id) if body.parent_id else None
    return CategoryResponse.of(await categories.create(session, body.name, parent_id))


@admin.get("/categories/{category_id}", responses=refusals({404: "No such Category."}))
async def show_category(session: Session, category_id: UUID) -> CategoryResponse:
    return CategoryResponse.of(await categories.get(session, CategoryId(category_id)))


@admin.put("/categories/{category_id}", responses=refusals({404: "No such Category.", 409: "category-name-taken"}))
async def rename_category(session: Session, category_id: UUID, body: CategoryName) -> CategoryResponse:
    return CategoryResponse.of(await categories.rename(session, CategoryId(category_id), body.name))


@admin.delete(
    "/categories/{category_id}",
    status_code=204,
    responses=refusals({404: "No such Category.", 409: "category-has-children or category-has-products"}),
)
async def delete_category(session: Session, category_id: UUID) -> None:
    await categories.delete(session, CategoryId(category_id))


@admin.get("/products")
async def list_all_products(
    session: Session, page: PageNumber = 1, page_size: PageSize = 20
) -> Listing[AdminProductSummary]:
    found = await storefront.everything(session, page, page_size)
    items = [
        AdminProductSummary(**ProductCard.of(card).model_dump(), status=card.status, created_at=card.created_at)
        for card in found.items
    ]
    return Listing(items=items, page=page, page_size=page_size, total_count=found.total_count)


@admin.post("/products", status_code=201, dependencies=[Depends(_index_afterwards)])
async def create_product(session: Session, body: NewProduct) -> AdminProduct:
    return AdminProduct.of(await products.create(session, body.details()))


@admin.get("/products/{product_id}", responses=refusals({404: "No such Product."}))
async def show_any_product(session: Session, product_id: UUID) -> AdminProduct:
    return AdminProduct.of(await products.get(session, ProductId(product_id)))


@admin.put(
    "/products/{product_id}",
    dependencies=[Depends(_index_afterwards)],
    responses=refusals({404: "No such Product.", 409: CHANGED}),
)
async def edit_product(session: Session, product_id: UUID, body: EditedProduct) -> AdminProduct:
    return AdminProduct.of(await products.edit(session, ProductId(product_id), body.version, body.details()))


@admin.post("/products/{product_id}/publish", responses=refusals({404: "No such Product.", 409: CHANGED}))
async def publish_product(session: Session, product_id: UUID, body: Versioned) -> AdminProduct:
    return AdminProduct.of(await products.publish(session, ProductId(product_id), body.version))


@admin.post("/products/{product_id}/unpublish", responses=refusals({404: "No such Product.", 409: CHANGED}))
async def unpublish_product(session: Session, product_id: UUID, body: Versioned) -> AdminProduct:
    return AdminProduct.of(await products.unpublish(session, ProductId(product_id), body.version))


@admin.post(
    "/products/{product_id}/images",
    responses=refusals({404: "No such Product.", 409: f"image-limit-reached or {CHANGED}"}),
)
async def add_image(session: Session, product_id: UUID, body: NewImage) -> AdminProduct:
    return AdminProduct.of(await products.add_image(session, ProductId(product_id), ImageId(body.image_id)))


@admin.put("/products/{product_id}/images/order", responses=refusals({404: "No such Product.", 409: CHANGED}))
async def reorder_images(session: Session, product_id: UUID, body: ImageOrder) -> AdminProduct:
    order = [ImageId(i) for i in body.image_ids]
    return AdminProduct.of(await products.reorder_images(session, ProductId(product_id), body.version, order))


@admin.delete(
    "/products/{product_id}/images/{image_id}", responses=refusals({404: "No such Product or image.", 409: CHANGED})
)
async def remove_image(session: Session, product_id: UUID, image_id: UUID, version: Version) -> AdminProduct:
    return AdminProduct.of(await products.remove_image(session, ProductId(product_id), version, ImageId(image_id)))
