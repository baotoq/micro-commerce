"""What Admins do, and that nobody else can."""

from concurrent.futures import ThreadPoolExecutor
from uuid import uuid4

import httpx
import pytest

from tests.conftest import AUDIENCE, IdentityProvider, RunningService, new_key
from tests.shop import edit, new_category, new_product, ok, publish, published, refused, unique

pytestmark = pytest.mark.integration

SOME_ID = uuid4()
OPERATIONS = [
    ("POST", "/api/admin/categories"),
    ("GET", f"/api/admin/categories/{SOME_ID}"),
    ("PUT", f"/api/admin/categories/{SOME_ID}"),
    ("DELETE", f"/api/admin/categories/{SOME_ID}"),
    ("GET", "/api/admin/products"),
    ("POST", "/api/admin/products"),
    ("GET", f"/api/admin/products/{SOME_ID}"),
    ("PUT", f"/api/admin/products/{SOME_ID}"),
    ("POST", f"/api/admin/products/{SOME_ID}/publish"),
    ("POST", f"/api/admin/products/{SOME_ID}/unpublish"),
    ("POST", f"/api/admin/products/{SOME_ID}/images"),
    ("PUT", f"/api/admin/products/{SOME_ID}/images/order"),
    ("DELETE", f"/api/admin/products/{SOME_ID}/images/{SOME_ID}"),
]


@pytest.mark.parametrize(("method", "path"), OPERATIONS)
def test_only_an_admin_gets_in(service: RunningService, identity: IdentityProvider, method: str, path: str) -> None:
    with service.client() as visitor, service.client(identity.token(roles=["offline_access"])) as buyer:
        refused(visitor.request(method, path), 401)
        refused(buyer.request(method, path), 403)


def test_a_token_that_is_not_right_is_refused(service: RunningService, identity: IdentityProvider) -> None:
    wrong = [
        "nonsense",
        identity.token(exp=1),
        identity.token(aud="another-app"),
        identity.token(iss="https://elsewhere.test"),
        identity.token(key=new_key()),
    ]
    for token in wrong:
        with service.client(token) as client:
            refused(client.get("/api/admin/products"), 401)
    with service.client(identity.token(aud=["account", AUDIENCE])) as client:
        ok(client.get("/api/admin/products"))


def test_an_admin_adds_and_edits_a_product(admin: httpx.Client) -> None:
    category = new_category(admin)["id"]
    other = new_category(admin)["id"]
    created = new_product(admin, category, name="  Stoneware mug ", description="")
    assert (created["name"], created["description"], created["status"], created["version"]) == (
        "Stoneware mug", None, "Draft", 1,
    )  # fmt: skip

    edited = ok(edit(admin, created, name="Cup", price=90_000, categoryId=other))

    assert (edited["name"], edited["price"], edited["categoryId"], edited["version"]) == ("Cup", 90_000, other, 2)
    assert ok(admin.get(f"/api/admin/products/{created['id']}")) == edited


def test_the_second_of_two_admins_to_save_is_told(admin: httpx.Client) -> None:
    read = new_product(admin, new_category(admin)["id"])
    path = f"/api/admin/products/{read['id']}"
    ok(edit(admin, read, price=1))

    stale = [
        edit(admin, read, price=2),
        admin.post(f"{path}/publish", json={"version": read["version"]}),
        admin.put(f"{path}/images/order", json={"version": read["version"], "imageIds": []}),
        admin.delete(f"{path}/images/{uuid4()}", params={"version": read["version"]}),
    ]

    for response in stale:
        refused(response, 409, "product-version-conflict")
    assert ok(admin.get(path))["price"] == 1


def test_of_many_saves_at_once_one_wins(admin: httpx.Client) -> None:
    read = new_product(admin, new_category(admin)["id"])

    with ThreadPoolExecutor(8) as pool:
        statuses = list(pool.map(lambda price: edit(admin, read, price=price).status_code, range(1, 9)))

    assert sorted(statuses) == [200] + [409] * 7


def test_wrong_input_is_named_by_field(admin: httpx.Client) -> None:
    category = new_category(admin)["id"]
    right = {"name": "Mug", "categoryId": category, "price": 1}

    def errors(body: object) -> set[str]:
        return set(refused(admin.post("/api/admin/products", json=body), 400)["errors"])

    assert errors({}) == {"name", "categoryId", "price"}
    assert errors(right | {"name": " ", "price": 0}) == {"name", "price"}
    assert errors(right | {"price": "12"}) == {"price"}
    assert errors(right | {"categoryId": str(uuid4())}) == {"categoryId"}
    unreadable = admin.post("/api/admin/products", content="{", headers={"Content-Type": "application/json"})
    assert set(refused(unreadable, 400)["errors"]) == {"body"}


def test_images_are_added_ordered_and_removed(admin: httpx.Client) -> None:
    product = new_product(admin, new_category(admin)["id"])
    path = f"/api/admin/products/{product['id']}/images"
    first, second = str(uuid4()), str(uuid4())
    for image in (first, second, second):
        product = ok(admin.post(path, json={"imageId": image}))
    assert (product["imageIds"], product["version"]) == ([first, second], 3)

    product = ok(admin.put(f"{path}/order", json={"imageIds": [second, first], "version": 3}))
    assert product["imageIds"] == [second, first]
    refused(admin.put(f"{path}/order", json={"imageIds": [second], "version": 4}), 400)

    product = ok(admin.delete(f"{path}/{second}", params={"version": 4}))
    assert product["imageIds"] == [first]
    refused(admin.delete(f"{path}/{second}", params={"version": 5}), 404)


def test_a_tenth_image_is_refused(admin: httpx.Client) -> None:
    path = f"/api/admin/products/{new_product(admin, new_category(admin)['id'])['id']}/images"
    for _ in range(9):
        ok(admin.post(path, json={"imageId": str(uuid4())}))

    refused(admin.post(path, json={"imageId": str(uuid4())}), 409, "image-limit-reached")


def test_the_admins_list_has_every_status(admin: httpx.Client) -> None:
    category = new_category(admin)["id"]
    draft, shown = new_product(admin, category), published(admin, category)

    page = ok(admin.get("/api/admin/products", params={"pageSize": 1000}))

    assert page["pageSize"] == 100
    statuses = {p["id"]: p["status"] for p in page["items"]}
    assert (statuses[draft["id"]], statuses[shown["id"]]) == ("Draft", "Published")


def test_an_unknown_product_or_category_is_not_found(admin: httpx.Client) -> None:
    refused(admin.get(f"/api/admin/products/{uuid4()}"), 404)
    refused(admin.post(f"/api/admin/products/{uuid4()}/publish", json={"version": 1}), 404)
    refused(admin.get(f"/api/admin/categories/{uuid4()}"), 404)
    refused(admin.put(f"/api/admin/categories/{uuid4()}", json={"name": "x"}), 404)
    refused(admin.delete(f"/api/admin/categories/{uuid4()}"), 404)


def test_siblings_have_different_names(admin: httpx.Client) -> None:
    top = new_category(admin)
    child = new_category(admin, top["id"], "Đồ gốm")
    other = new_category(admin, top["id"])

    refused(
        admin.post("/api/admin/categories", json={"name": "ĐỒ GỐM", "parentId": top["id"]}), 409, "category-name-taken"
    )
    refused(admin.put(f"/api/admin/categories/{other['id']}", json={"name": "đồ gốm "}), 409, "category-name-taken")
    refused(admin.post("/api/admin/categories", json={"name": top["name"].upper()}), 409, "category-name-taken")
    # Elsewhere in the tree the name is free, and a Category may change the letter case of its own.
    new_category(admin, other["id"], "Đồ gốm")
    assert ok(admin.put(f"/api/admin/categories/{child['id']}", json={"name": "ĐỒ GỐM"}))["name"] == "ĐỒ GỐM"


def test_only_a_leaf_holds_products_and_only_an_empty_one_is_deleted(admin: httpx.Client) -> None:
    top = new_category(admin)["id"]
    leaf = new_category(admin, top)["id"]
    product = new_product(admin, leaf)
    has_products, has_children = "category-has-products", "category-has-children"

    assert "categoryId" in refused(edit(admin, product, categoryId=top), 400)["errors"]
    refused(admin.post("/api/admin/categories", json={"name": "x", "parentId": leaf}), 409, has_products)
    refused(admin.delete(f"/api/admin/categories/{leaf}"), 409, has_products)
    refused(admin.delete(f"/api/admin/categories/{top}"), 409, has_children)
    assert "parentId" in refused(
        admin.post("/api/admin/categories", json={"name": "x", "parentId": str(uuid4())}), 400
    )["errors"]  # fmt: skip

    ok(edit(admin, product, categoryId=new_category(admin)["id"]))
    assert admin.delete(f"/api/admin/categories/{leaf}").status_code == 204
    assert admin.delete(f"/api/admin/categories/{top}").status_code == 204


def test_a_race_never_leaves_a_product_in_a_category_with_children(admin: httpx.Client) -> None:
    def race(_: int) -> None:
        leaf = new_category(admin)["id"]
        body = {"name": "Mug", "categoryId": leaf, "price": 1}
        with ThreadPoolExecutor(2) as pool:
            product = pool.submit(admin.post, "/api/admin/products", json=body)
            child = pool.submit(admin.post, "/api/admin/categories", json={"name": "Child", "parentId": leaf})
        assert sorted([product.result().status_code, child.result().status_code]) in ([201, 400], [201, 409])

    with ThreadPoolExecutor(4) as pool:
        list(pool.map(race, range(20)))


def test_an_unpublished_product_can_be_published_again(admin: httpx.Client) -> None:
    product = published(admin, new_category(admin)["id"], name=unique("Lamp"))
    path = f"/api/admin/products/{product['id']}/unpublish"

    draft = ok(admin.post(path, json={"version": product["version"]}))

    assert (draft["status"], publish(admin, draft)["status"]) == ("Draft", "Published")
