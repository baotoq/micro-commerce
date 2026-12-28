"""The rules of Categories and Products. It knows nothing of databases or the web."""

from collections.abc import Sequence
from dataclasses import dataclass
from datetime import datetime
from enum import StrEnum
from typing import NewType
from uuid import UUID, uuid7

ProductId = NewType("ProductId", UUID)
CategoryId = NewType("CategoryId", UUID)
ImageId = NewType("ImageId", UUID)
"""Where Media keeps the file."""

MAX_CATEGORY_NAME = 100
MAX_NAME = 200
MAX_DESCRIPTION = 5000
MAX_IMAGES = 9
MAX_PRICE = 9_007_199_254_740_991
"""What a number in JavaScript holds exactly."""


class InvalidError(ValueError):
    """Values that break a rule: what is wrong, by field."""

    def __init__(self, errors: dict[str, str]) -> None:
        super().__init__("; ".join(errors.values()))
        self.errors = errors


class ImageLimitError(Exception):
    """The Product already has the most images that it may have."""


class ProductStatus(StrEnum):
    DRAFT = "Draft"
    PUBLISHED = "Published"


class Category:
    """A node in the shop's Category tree. Its parent never changes.

    The rules that involve other rows, such as that only a leaf holds Products, are in categories.py.
    """

    id: CategoryId
    name: str
    name_key: str
    """The name without letter case, by which siblings must differ."""
    parent_id: CategoryId | None

    def __init__(self, name: str, parent_id: CategoryId | None = None) -> None:
        self.id = CategoryId(uuid7())
        self.parent_id = parent_id
        self.rename(name)

    def rename(self, name: str) -> None:
        name = name.strip()
        if not _is_text(name, MAX_CATEGORY_NAME):
            raise InvalidError({"name": f"name must be 1 to {MAX_CATEGORY_NAME} characters."})
        self.name = name
        self.name_key = name.casefold()


@dataclass(frozen=True)
class ProductDetails:
    """What an Admin fills in."""

    name: str
    description: str | None
    category_id: CategoryId
    price: int


class Product:
    """What the shop sells. Every change raises its version, so that nobody saves over a change they haven't seen."""

    id: ProductId
    name: str
    description: str | None
    category_id: CategoryId
    price: int
    """In whole đồng."""
    status: ProductStatus
    image_ids: list[ImageId]
    """In order; the first is the cover. Replaced on a change, never changed in place."""
    created_at: datetime
    version: int

    def __init__(self, details: ProductDetails, now: datetime) -> None:
        self.id = ProductId(uuid7())
        self.status = ProductStatus.DRAFT
        self.image_ids = []
        self.created_at = now
        self.version = 1
        self._fill_in(details)

    def edit(self, details: ProductDetails) -> None:
        self._fill_in(details)
        self.version += 1

    def publish(self) -> None:
        self._move_to(ProductStatus.PUBLISHED)

    def unpublish(self) -> None:
        self._move_to(ProductStatus.DRAFT)

    def add_image(self, image_id: ImageId) -> None:
        """Adds the image as the last one. Adding it again changes nothing."""
        if image_id in self.image_ids:
            return
        if len(self.image_ids) >= MAX_IMAGES:
            raise ImageLimitError
        self._show([*self.image_ids, image_id])

    def reorder_images(self, order: Sequence[ImageId]) -> None:
        if sorted(order) != sorted(self.image_ids):
            raise InvalidError({"imageIds": "imageIds must list each of the Product's images exactly once."})
        self._show([*order])

    def remove_image(self, image_id: ImageId) -> bool:
        """Returns False when the Product has no such image."""
        if image_id not in self.image_ids:
            return False
        self._show([i for i in self.image_ids if i != image_id])
        return True

    def _show(self, image_ids: list[ImageId]) -> None:
        self.image_ids = image_ids
        self.version += 1

    def _move_to(self, status: ProductStatus) -> None:
        if self.status != status:
            self.status = status
            self.version += 1

    def _fill_in(self, details: ProductDetails) -> None:
        name = details.name.strip()
        description = (details.description or "").strip() or None
        errors = {}
        if not _is_text(name, MAX_NAME):
            errors["name"] = f"name must be 1 to {MAX_NAME} characters."
        if description and not _is_text(description, MAX_DESCRIPTION):
            errors["description"] = f"description must be at most {MAX_DESCRIPTION} characters."
        if not 0 < details.price <= MAX_PRICE:
            errors["price"] = f"price must be above 0 and at most {MAX_PRICE}."
        if errors:
            raise InvalidError(errors)
        self.name = name
        self.description = description
        self.category_id = details.category_id
        self.price = details.price


def _is_text(value: str, max_length: int) -> bool:
    # PostgreSQL can't store the NUL character.
    return 0 < len(value) <= max_length and "\0" not in value
