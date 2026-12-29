"""What visitors, Cart and Checkout read."""

import time
import unicodedata
from collections.abc import Iterator
from uuid import uuid4

import grpc
import httpx
import pytest
from alembic import command

from catalog.database import migrations
from catalog.v1 import catalog_pb2 as pb
from catalog.v1.catalog_pb2_grpc import CatalogServiceStub
from tests.conftest import RunningService
from tests.shop import browse, edit, ids, new_category, new_product, ok, published, refused

pytestmark = pytest.mark.integration


def test_it_is_healthy_and_its_tables_are_what_the_code_expects(visitor: httpx.Client, database_url: str) -> None:
    assert visitor.get("/health").status_code == 200
    command.check(migrations(database_url))


def test_a_visitor_sees_a_product_and_never_a_draft(admin: httpx.Client, visitor: httpx.Client) -> None:
    category = new_category(admin)
    draft = new_product(admin, category["id"])
    product = published(admin, category["id"], description="350 ml")
    images = [str(uuid4()), str(uuid4())]
    for image in images:
        ok(admin.post(f"/api/admin/products/{product['id']}/images", json={"imageId": image}))

    assert ok(visitor.get(f"/api/shop/products/{product['id']}")) == {
        "id": product["id"],
        "name": product["name"],
        "description": "350 ml",
        "category": {"id": category["id"], "name": category["name"]},
        "price": 120_000,
        "imageIds": images,
    }
    refused(visitor.get(f"/api/shop/products/{draft['id']}"), 404)
    refused(visitor.get(f"/api/shop/products/{uuid4()}"), 404)
    refused(visitor.get("/api/shop/products/not-an-id"), 400)
    [card] = browse(visitor, categoryId=category["id"])["items"]
    assert (card["id"], card["coverImageId"]) == (product["id"], images[0])


def test_search_needs_every_word_and_puts_the_best_match_first(admin: httpx.Client, visitor: httpx.Client) -> None:
    category, word = new_category(admin)["id"], f"w{uuid4().hex}"
    in_name = published(admin, category, name=f"Blue mugs {word}")
    in_description = published(admin, category, name="Saucer", description=f"Goes with a mug, {word}")
    published(admin, category, name=f"Plate {word}")

    found = browse(visitor, query=f"mug {word}")

    assert ids(found["items"]) == [in_name["id"], in_description["id"]]
    assert browse(visitor, query=f"mug {word} missing")["totalCount"] == 0


def test_words_are_found_without_their_accents(admin: httpx.Client, visitor: httpx.Client) -> None:
    category = new_category(admin)["id"]
    for name in ("Áo khoác dạ", "Đèn bàn học", "Bàn phím cơ", "Sách kết bạn", "Bút bi xanh", "Ấm trà gốm", "Bi sắt"):
        published(admin, category, name=name, description=None)

    def find(query: str) -> list[str]:
        return [p["name"] for p in browse(visitor, query=query, categoryId=category)["items"]]

    assert find("ao khoac") == ["Áo khoác dạ"]
    assert find("ĐÈN ban") == ["Đèn bàn học"]
    assert set(find("ban")) == {"Đèn bàn học", "Bàn phím cơ", "Sách kết bạn"}
    # Accents that were typed count.
    assert set(find("bàn")) == {"Đèn bàn học", "Bàn phím cơ"}
    # In English, "but" and "am" are too common to look for.
    assert find("am") == ["Ấm trà gốm"]
    assert find("but bi")[0] == "Bút bi xanh"


def test_a_letter_and_its_accent_may_be_typed_apart(admin: httpx.Client, visitor: httpx.Client) -> None:
    """Some Vietnamese keyboards do that. It looks the same, but the characters are others."""
    category = new_category(admin)["id"]
    apart = unicodedata.normalize("NFD", "Áo dài")
    for name in ("Áo dài", apart):
        published(admin, category, name=name, description=None)

    for query in ("Áo dài", apart, "ao dai"):
        assert browse(visitor, query=query, categoryId=category)["totalCount"] == 2


def test_strange_search_text_is_no_error(visitor: httpx.Client) -> None:
    for text in ("'; DROP TABLE products; --", '"unclosed', "& | !", "nul\0", "  "):
        browse(visitor, query=text)
    assert "query" in refused(visitor.get("/api/shop/products", params={"query": "x" * 201}), 400)["errors"]


def test_a_category_shows_what_is_in_its_children(admin: httpx.Client, visitor: httpx.Client) -> None:
    top = new_category(admin)["id"]
    child = new_category(admin, top)["id"]
    leaf, other = new_category(admin, child)["id"], new_category(admin, top)["id"]
    older, newer = published(admin, leaf), published(admin, other)

    assert ids(browse(visitor, categoryId=top)["items"]) == [newer["id"], older["id"]]
    assert ids(browse(visitor, categoryId=child)["items"]) == [older["id"]]
    assert browse(visitor, categoryId=str(uuid4()))["totalCount"] == 0


def test_lists_have_pages(admin: httpx.Client, visitor: httpx.Client) -> None:
    category = new_category(admin)["id"]
    newest_first = [published(admin, category)["id"] for _ in range(5)][::-1]

    second = browse(visitor, categoryId=category, page=2, pageSize=2)

    assert (ids(second["items"]), second["page"], second["pageSize"], second["totalCount"]) == (
        newest_first[2:4],
        2,
        2,
        5,
    )
    assert browse(visitor, categoryId=category, page=9)["items"] == []
    assert browse(visitor, pageSize=5000)["pageSize"] == 100
    for wrong in ({"page": 0}, {"pageSize": 0}, {"page": 10**30}):
        refused(visitor.get("/api/shop/products", params=wrong), 400)


def test_the_tree_nests_categories_by_name(admin: httpx.Client, visitor: httpx.Client) -> None:
    top = new_category(admin)
    for name in ("plates", "Bowls", "Mugs"):
        new_category(admin, top["id"], name)

    tree = visitor.get("/api/shop/categories").json()

    [mine] = [node for node in tree if node["id"] == top["id"]]
    assert [child["name"] for child in mine["children"]] == ["Bowls", "Mugs", "plates"]
    [home] = [node for node in tree if node["name"] == "Home"]
    assert [child["name"] for child in home["children"]] == ["Bedding", "Kitchen"]


def test_recommendations_are_the_newest_others_of_the_category(admin: httpx.Client, visitor: httpx.Client) -> None:
    category = new_category(admin)["id"]
    products = [published(admin, category)["id"] for _ in range(6)]
    draft = new_product(admin, category)["id"]

    def recommended(product_id: str) -> list[str]:
        return ids(visitor.get(f"/api/shop/products/{product_id}/recommendations").raise_for_status().json())

    assert recommended(products[5]) == [products[4], products[3], products[2], products[1]]
    assert recommended(products[4]) == [products[5], products[3], products[2], products[1]]
    # Nothing about a Draft gets out, not even its Category.
    assert recommended(draft) == recommended(str(uuid4())) == []


@pytest.fixture
def catalog(service: RunningService) -> Iterator[CatalogServiceStub]:
    with grpc.insecure_channel(f"127.0.0.1:{service.config.grpc_port}") as channel:
        yield CatalogServiceStub(channel)  # type: ignore[no-untyped-call]


def test_checkout_reads_the_current_name_and_price(
    service: RunningService, admin: httpx.Client, catalog: CatalogServiceStub
) -> None:
    category = new_category(admin)["id"]
    product, draft = published(admin, category), new_product(admin, category)
    ok(edit(admin, product, name="Renamed", price=5))
    image = str(uuid4())
    pictured = published(admin, category)
    ok(admin.post(f"/api/admin/products/{pictured['id']}/images", json={"imageId": image}))

    def read(*product_ids: str) -> list[pb.Product]:
        request = pb.GetProductsRequest(product_ids=product_ids)
        metadata = [("authorization", f"Bearer {service.config.grpc_token}")]
        return list(catalog.GetProducts(request, metadata=metadata, timeout=10).products)

    assert read(product["id"], draft["id"], str(uuid4())) == [pb.Product(id=product["id"], name="Renamed", price=5)]
    assert read(pictured["id"])[0].cover_image_id == image
    assert read() == []
    assert read(*[str(uuid4())] * 50) == []
    for wrong in ([str(uuid4())] * 51, ["not-an-id"]):
        with pytest.raises(grpc.RpcError) as error:
            read(*wrong)
        assert error.value.code() == grpc.StatusCode.INVALID_ARGUMENT


def test_a_grpc_call_without_the_token_is_refused(catalog: CatalogServiceStub) -> None:
    for metadata in ([], [("authorization", "Bearer guess")]):
        with pytest.raises(grpc.RpcError) as error:
            catalog.GetProducts(pb.GetProductsRequest(), metadata=metadata, timeout=10)
        assert error.value.code() == grpc.StatusCode.UNAUTHENTICATED


@pytest.mark.performance
def test_the_home_page_is_fast_with_ten_thousand_products(
    admin: httpx.Client, visitor: httpx.Client, database_url: str
) -> None:
    """038 FR-010."""
    import psycopg  # noqa: PLC0415

    category = new_category(admin)["id"]
    words = ["mug", "cup", "bowl", "plate", "lamp", "shirt", "dress", "phone", "laptop", "towel"]
    with psycopg.connect(database_url) as connection:
        connection.execute(
            """
            INSERT INTO products (id, name, description, category_id, price, status, image_ids, created_at, version)
            SELECT gen_random_uuid(), (%(words)s::text[])[1 + n %% 10] || ' number ' || n,
                   'A fine ' || (%(words)s::text[])[1 + (n + 3) %% 10] || ' for everyday use',
                   %(category)s, 10000 + n, 'Published', '{}', now() + n * interval '1 second', 1
            FROM generate_series(1, 10000) n
            """,
            {"words": words, "category": category},
        )
        connection.commit()
    queries: list[dict[str, str | int]] = [
        {}, {"query": "mugs"}, {"query": "lamp everyday"}, {"categoryId": category}, {"query": "plates", "page": 3},
    ]  # fmt: skip
    assert browse(visitor)["totalCount"] >= 10_000

    timings = []
    for i in range(100):
        start = time.perf_counter()
        browse(visitor, **queries[i % len(queries)])
        timings.append(time.perf_counter() - start)

    p95 = sorted(timings)[94]
    print(f"p95: {p95 * 1000:.0f} ms")
    assert p95 < 0.5
