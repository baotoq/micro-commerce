"""What tests need of the shop. They share a database, so each makes Categories and Products of its own."""

from typing import Any, cast
from uuid import uuid4

import httpx

type Json = dict[str, Any]


def unique(prefix: str) -> str:
    return f"{prefix} {uuid4().hex}"


def new_category(admin: httpx.Client, parent_id: str | None = None, name: str | None = None) -> Json:
    return ok(
        admin.post("/api/admin/categories", json={"name": name or unique("Category"), "parentId": parent_id}), 201
    )


def new_product(admin: httpx.Client, category_id: str, **changes: Any) -> Json:
    body = {"name": unique("Mug"), "description": "350 ml", "categoryId": category_id, "price": 120_000} | changes
    return ok(admin.post("/api/admin/products", json=body), 201)


def publish(admin: httpx.Client, product: Json) -> Json:
    return ok(admin.post(f"/api/admin/products/{product['id']}/publish", json={"version": product["version"]}))


def published(admin: httpx.Client, category_id: str, **changes: Any) -> Json:
    return publish(admin, new_product(admin, category_id, **changes))


def edit(admin: httpx.Client, product: Json, **changes: Any) -> httpx.Response:
    return admin.put(f"/api/admin/products/{product['id']}", json=product | changes)


def browse(client: httpx.Client, **query: str | int) -> Json:
    return ok(client.get("/api/shop/products", params=query))


def ids(products: list[Json]) -> list[str]:
    return [p["id"] for p in products]


def ok(response: httpx.Response, status: int = 200) -> Json:
    assert response.status_code == status, response.text
    return cast("Json", response.json())


def refused(response: httpx.Response, status: int, type_: str | None = None) -> Json:
    assert response.status_code == status, response.text
    assert response.headers["content-type"] == "application/problem+json"
    problem = cast("Json", response.json())
    assert problem.get("type") == type_
    return problem
