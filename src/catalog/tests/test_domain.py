from datetime import UTC, datetime
from uuid import uuid4

import pytest

from catalog.domain import (
    MAX_IMAGES,
    MAX_PRICE,
    Category,
    CategoryId,
    ImageId,
    ImageLimitError,
    InvalidError,
    Product,
    ProductDetails,
    ProductStatus,
)

NOW = datetime(2026, 12, 28, tzinfo=UTC)


def details(name: str = "Mug", description: str | None = None, price: int = 120_000) -> ProductDetails:
    return ProductDetails(name, description, CategoryId(uuid4()), price)


def new_images(count: int) -> list[ImageId]:
    return [ImageId(uuid4()) for _ in range(count)]


def with_images(count: int) -> Product:
    product = Product(details(), NOW)
    for image in new_images(count):
        product.add_image(image)
    return product


def test_a_new_product_is_a_draft_without_images() -> None:
    product = Product(details("  Mug ", "  "), NOW)

    assert (product.name, product.description) == ("Mug", None)
    assert (product.status, product.image_ids, product.version) == (ProductStatus.DRAFT, [], 1)


@pytest.mark.parametrize(
    ("wrong", "field"),
    [
        (details(name="  "), "name"),
        (details(name="x" * 201), "name"),
        (details(name="nul\0"), "name"),
        (details(description="x" * 5001), "description"),
        (details(price=0), "price"),
        (details(price=MAX_PRICE + 1), "price"),
    ],
)
def test_wrong_details_are_refused_by_field_and_change_nothing(wrong: ProductDetails, field: str) -> None:
    product = Product(details("Before"), NOW)

    with pytest.raises(InvalidError) as error:
        product.edit(wrong)

    assert list(error.value.errors) == [field]
    assert (product.name, product.version) == ("Before", 1)


def test_every_wrong_field_is_named_at_once() -> None:
    wrong = details(name="", description="x" * 5001, price=-1)

    with pytest.raises(InvalidError) as error:
        Product(wrong, NOW)

    assert set(error.value.errors) == {"name", "description", "price"}


def test_every_change_raises_the_version_and_a_repeat_does_not() -> None:
    product = Product(details(), NOW)
    [image] = new_images(1)

    product.edit(details("Cup"))
    product.publish()
    product.publish()
    product.add_image(image)
    product.add_image(image)

    assert (product.name, product.status, product.version) == ("Cup", ProductStatus.PUBLISHED, 4)
    product.unpublish()
    assert (product.status, product.version) == (ProductStatus.DRAFT, 5)


def test_a_product_has_at_most_nine_images() -> None:
    product = with_images(MAX_IMAGES)

    with pytest.raises(ImageLimitError):
        product.add_image(ImageId(uuid4()))
    product.add_image(product.image_ids[0])

    assert (len(product.image_ids), product.version) == (MAX_IMAGES, 1 + MAX_IMAGES)


def test_images_keep_the_order_that_an_admin_gives_them() -> None:
    product = with_images(3)
    first, second, third = product.image_ids

    product.reorder_images([third, first, second])
    assert product.image_ids == [third, first, second]

    assert product.remove_image(third)
    assert product.image_ids == [first, second]
    assert not product.remove_image(third)


@pytest.mark.parametrize("change", ["missing", "twice", "unknown"])
def test_a_new_order_names_each_image_once(change: str) -> None:
    product = with_images(2)
    first, second = product.image_ids
    order = {"missing": [first], "twice": [first, first], "unknown": [first, *new_images(1)]}[change]

    with pytest.raises(InvalidError):
        product.reorder_images(order)

    assert product.image_ids == [first, second]


def test_category_names_are_trimmed_and_compared_without_letter_case() -> None:
    category = Category("  Đồ Gốm ")

    assert (category.name, category.name_key) == ("Đồ Gốm", "đồ gốm")
    with pytest.raises(InvalidError):
        category.rename("x" * 101)
