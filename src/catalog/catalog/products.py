"""What Admins do with Products."""

from datetime import UTC, datetime

from sqlalchemy.ext.asyncio import AsyncSession
from sqlalchemy.orm.exc import StaleDataError

from catalog.categories import require_leaf
from catalog.domain import ImageId, ImageLimitError, Product, ProductDetails, ProductId
from catalog.problems import Problem, conflict, not_found


async def get(session: AsyncSession, product_id: ProductId) -> Product:
    product = await session.get(Product, product_id)
    if product is None:
        raise not_found()
    return product


async def create(session: AsyncSession, details: ProductDetails) -> Product:
    product = Product(details, datetime.now(UTC))
    await require_leaf(session, details.category_id)
    session.add(product)
    await session.commit()
    return product


async def edit(session: AsyncSession, product_id: ProductId, version: int, details: ProductDetails) -> Product:
    product = await _read(session, product_id, version)
    if product.category_id != details.category_id:
        await require_leaf(session, details.category_id)
    product.edit(details)
    return await _save(session, product)


async def publish(session: AsyncSession, product_id: ProductId, version: int) -> Product:
    product = await _read(session, product_id, version)
    product.publish()
    return await _save(session, product)


async def unpublish(session: AsyncSession, product_id: ProductId, version: int) -> Product:
    product = await _read(session, product_id, version)
    product.unpublish()
    return await _save(session, product)


async def add_image(session: AsyncSession, product_id: ProductId, image_id: ImageId) -> Product:
    """Needs no version: an image that was uploaded is added to whatever is there now."""
    product = await get(session, product_id)
    try:
        product.add_image(image_id)
    except ImageLimitError as error:
        raise conflict("image-limit-reached", "The Product has the most images that it may have.") from error
    return await _save(session, product)


async def reorder_images(session: AsyncSession, product_id: ProductId, version: int, order: list[ImageId]) -> Product:
    product = await _read(session, product_id, version)
    product.reorder_images(order)
    return await _save(session, product)


async def remove_image(session: AsyncSession, product_id: ProductId, version: int, image_id: ImageId) -> Product:
    product = await _read(session, product_id, version)
    if not product.remove_image(image_id):
        raise not_found()
    return await _save(session, product)


async def _read(session: AsyncSession, product_id: ProductId, version: int) -> Product:
    """The Product, as long as it is still the one that the Admin read."""
    product = await get(session, product_id)
    if product.version != version:
        raise _changed()
    return product


async def _save(session: AsyncSession, product: Product) -> Product:
    try:
        await session.commit()
    except StaleDataError as error:
        raise _changed() from error
    return product


def _changed() -> Problem:
    return conflict("product-version-conflict", "The Product changed in the meantime.")
