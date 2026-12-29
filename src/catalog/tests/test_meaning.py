"""Search by meaning, with the model that the shop runs."""

import os
import time
from collections.abc import Callable, Iterator
from contextlib import contextmanager
from typing import Any
from urllib.parse import urlsplit
from uuid import uuid4

import httpx
import psycopg
import pytest
from testcontainers.community.postgres import PostgresContainer
from testcontainers.core.container import DockerContainer

from tests.conftest import DATABASE, IdentityProvider, RunningService, free_port, new_config
from tests.shop import Json, browse, edit, new_category, new_product, ok, published

pytestmark = pytest.mark.integration

# As in the AppHost.
RUNNER = "docker/model-runner:v1.2.11"
MODEL = "ai/embeddinggemma:q4_0"
RUNNER_PORT = 12434
SETTINGS = {
    "LLAMA_ARG_CTX_SIZE": "2048",
    "LLAMA_ARG_UBATCH": "2048",
    "LLAMA_ARG_N_PARALLEL": "1",
    "LLAMA_ARG_THREADS": "2",
    "LLAMA_ARG_REPACK": "0",
}


@pytest.fixture(scope="module")
def runner() -> Iterator[str]:
    """Where the model answers. It is downloaded from Docker Hub each time: 278 MB."""
    container = DockerContainer(RUNNER).with_envs(**SETTINGS)
    proxy, certificates = os.environ.get("HTTPS_PROXY"), os.environ.get("SSL_CERT_FILE")
    port, on_own_network = free_port(), True
    if proxy and certificates and urlsplit(proxy).hostname == "127.0.0.1":
        # A proxy on this machine, as in a cloud session, is only reached from this machine's own network.
        container.with_env("HTTPS_PROXY", proxy).with_env("SSL_CERT_FILE", "/ca.crt")
        container.with_env("MODEL_RUNNER_PORT", str(port))
        container.with_volume_mapping(certificates, "/ca.crt", "ro").with_kwargs(network_mode="host")
        on_own_network = False
    else:
        container.with_exposed_ports(RUNNER_PORT)
    with container:
        address = (
            f"http://{container.get_container_host_ip()}:{container.get_exposed_port(RUNNER_PORT)}"
            if on_own_network
            else f"http://127.0.0.1:{port}"
        )
        eventually(lambda: is_up(address))
        pulled = httpx.post(f"{address}/models/create", json={"from": MODEL}, timeout=300)
        assert "Model pulled successfully" in pulled.text, pulled.text[-500:]
        yield f"{address}/engines/v1"


def is_up(address: str) -> bool:
    try:
        return httpx.get(f"{address}/engines/status").is_success
    except httpx.TransportError:
        return False


def eventually(check: Callable[[], Any], seconds: float = 30) -> None:
    deadline = time.monotonic() + seconds
    while not check():
        assert time.monotonic() < deadline, "It didn't happen in time"
        time.sleep(0.1)


class Shop:
    """A shop of its own, because every Product in it counts."""

    def __init__(self, admin: httpx.Client, visitor: httpx.Client, database_url: str) -> None:
        self.admin, self.visitor, self.database_url = admin, visitor, database_url

    def find(self, query: str, **more: Any) -> list[str]:
        return [product["name"] for product in browse(self.visitor, query=query, **more)["items"]]

    def count_meanings(self) -> int:
        with psycopg.connect(self.database_url) as connection:
            row = connection.execute("SELECT count(*) FROM meanings").fetchone()
        return row[0] if row else 0


@contextmanager
def open_shop(identity: IdentityProvider, database_url: str, embeddings_url: str) -> Iterator[Shop]:
    service = RunningService(new_config(identity, database_url, embeddings_url=embeddings_url, embeddings_model=MODEL))
    try:
        with service.client(identity.token()) as admin, service.client() as visitor:
            yield Shop(admin, visitor, database_url)
    finally:
        service.stop()


@pytest.fixture(scope="module")
def own_database() -> Iterator[str]:
    with PostgresContainer(DATABASE, driver=None) as postgres:
        yield postgres.get_connection_url()


PRODUCTS = {
    "Wool overcoat": "Long, lined, for cold days",
    "Linen summer dress": "Light and airy",
    "Ceramic mug": "350 ml",
    "Chef's knife": "20 cm, carbon steel",
    "Gaming laptop": "16 GB RAM, RTX graphics",
    "Rain boots": "Rubber",
    "Áo khoác dạ nữ": "Dáng dài, giữ ấm",
}


@pytest.fixture(scope="module")
def shop(identity: IdentityProvider, runner: str, own_database: str) -> Iterator[Shop]:
    with open_shop(identity, own_database, runner) as shop:
        category = new_category(shop.admin)["id"]
        for name, description in PRODUCTS.items():
            published(shop.admin, category, name=name, description=description)
        eventually(lambda: shop.count_meanings() == len(PRODUCTS))
        yield shop


@pytest.mark.parametrize(
    ("query", "first"),
    [
        ("đồ mặc mùa đông", {"Wool overcoat", "Áo khoác dạ nữ"}),
        ("winter clothes", {"Wool overcoat", "Áo khoác dạ nữ"}),
        ("máy tính chơi game", {"Gaming laptop"}),
        ("trời mưa", {"Rain boots"}),
        ("dụng cụ nấu ăn", {"Chef's knife"}),
    ],
)
def test_a_visitor_finds_what_they_mean_in_either_language(shop: Shop, query: str, first: set[str]) -> None:
    assert set(shop.find(query)[: len(first)]) == first


def test_the_words_themselves_come_before_what_is_only_near(shop: Shop) -> None:
    found = shop.find("dress")
    assert found[0] == "Linen summer dress"
    assert "Gaming laptop" not in found


def test_words_without_their_accents_come_first_too(shop: Shop) -> None:
    assert shop.find("ao khoac")[0] == "Áo khoác dạ nữ"


def test_nonsense_finds_nothing(shop: Shop) -> None:
    assert shop.find("asdfgh") == []


def test_only_published_products_of_the_category_are_found_by_meaning(shop: Shop) -> None:
    other = new_category(shop.admin)["id"]
    before = shop.count_meanings()
    new_product(shop.admin, other, name="Down parka", description="For winter")
    published(shop.admin, other, name="Thermal gloves", description="For winter")
    eventually(lambda: shop.count_meanings() == before + 2)

    assert shop.find("đồ mặc mùa đông", categoryId=other) == ["Thermal gloves"]
    assert "Down parka" not in shop.find("đồ mặc mùa đông")


def test_an_edited_product_is_found_by_what_it_says_now(shop: Shop) -> None:
    category = new_category(shop.admin)["id"]
    product = published(shop.admin, category, name="Desk lamp", description="Bright")
    eventually(lambda: shop.find("đèn bàn", categoryId=category) == ["Desk lamp"])

    ok(edit(shop.admin, product, name="Swim shorts", description="For the beach"))

    eventually(lambda: shop.find("quần bơi", categoryId=category) == ["Swim shorts"])


def test_the_longest_text_fits_the_model(shop: Shop) -> None:
    category, before = new_category(shop.admin)["id"], shop.count_meanings()
    # A character that the model doesn't know takes the most tokens.
    published(shop.admin, category, name="𒀱" * 200, description="𒀱" * 5000)
    published(shop.admin, category, name="Short name", description="𒀱" * 5000)
    eventually(lambda: shop.count_meanings() == before + 2)
    browse(shop.visitor, query="𒀱" * 200)


def test_without_the_model_words_still_find_and_the_meaning_is_made_up_for_later(
    identity: IdentityProvider, runner: str, own_database: str
) -> None:
    word = f"w{uuid4().hex}"
    with open_shop(identity, own_database, f"http://127.0.0.1:{free_port()}/v1") as shop:
        before = shop.count_meanings()
        category = new_category(shop.admin)["id"]
        product: Json = published(shop.admin, category, name=f"Skis {word}", description="For snow")
        assert shop.find(word) == [product["name"]]
        assert shop.find("thể thao mùa đông", categoryId=category) == []
        assert shop.count_meanings() == before

    with open_shop(identity, own_database, runner) as shop:
        eventually(lambda: shop.find("thể thao mùa đông", categoryId=category) == [product["name"]])


@pytest.mark.performance
def test_search_is_fast_with_ten_thousand_products(identity: IdentityProvider, runner: str) -> None:
    """038 FR-010."""
    with (
        PostgresContainer(DATABASE, driver=None) as postgres,
        open_shop(identity, postgres.get_connection_url(), runner) as shop,
    ):
        category = new_category(shop.admin)["id"]
        with psycopg.connect(shop.database_url) as connection:
            connection.execute(
                """
                INSERT INTO products (id, name, description, category_id, price, status, image_ids, created_at, version)
                SELECT gen_random_uuid(), 'Mug number ' || n, 'For everyday use', %s, 10000, 'Published', '{}', now(), 1
                FROM generate_series(1, 10000) n
                """,
                [category],
            )
            connection.execute(
                """
                INSERT INTO meanings (product_id, model, text_hash, embedding)
                SELECT id, %s, md5(name || E'\n' || description), array_agg(random() - 0.5)::real[]::halfvec
                FROM products, generate_series(1, 768)
                GROUP BY id
                """,
                [MODEL],
            )
            connection.commit()

        timings = []
        for i in range(100):
            start = time.perf_counter()
            shop.find(["đồ mặc mùa đông", "mug", "winter clothes", "number 77"][i % 4])
            timings.append(time.perf_counter() - start)

    p95 = sorted(timings)[94]
    print(f"p95: {p95 * 1000:.0f} ms")
    assert p95 < 0.5
