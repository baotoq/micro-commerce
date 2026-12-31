"""The feature flags, with the flagd and the file that the shop runs."""

import json
import threading
from collections.abc import Callable, Iterator
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from tempfile import TemporaryDirectory
from typing import Any

import httpx
import pytest
from testcontainers.core.container import DockerContainer

from catalog.database import EMBEDDING_SIZE
from tests.conftest import IdentityProvider, RunningService, free_port, new_config
from tests.shop import browse, new_category, published
from tests.test_meaning import eventually

pytestmark = pytest.mark.integration

# As in the AppHost.
FLAGD = "ghcr.io/open-feature/flagd:v0.19.0"
SYNC_PORT, MANAGEMENT_PORT = 8015, 8014
FLAGS = Path(__file__).parents[2] / "flags" / "flags.json"


@pytest.fixture(scope="module")
def model() -> Iterator[str]:
    """Stands in for the model. To it all texts mean the same, so by meaning, every search finds every Product."""

    class Handler(BaseHTTPRequestHandler):
        def do_POST(self) -> None:
            texts = json.loads(self.rfile.read(int(self.headers["Content-Length"])))["input"]
            embedding = [1.0] * EMBEDDING_SIZE
            body = json.dumps({"data": [{"index": i, "embedding": embedding} for i in range(len(texts))]}).encode()
            self.send_response(200)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, *_: Any) -> None:
            pass

    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    yield f"http://127.0.0.1:{server.server_port}"
    server.shutdown()


class Flagd:
    """Runs on a copy of the shop's own file."""

    def __init__(self, folder: Path) -> None:
        # flagd doesn't run as root.
        folder.chmod(0o755)
        self._file = folder / "flags.json"
        self._file.write_text(FLAGS.read_text())
        self.container = (
            DockerContainer(FLAGD)
            .with_command("start --uri file:/flags/flags.json")
            .with_volume_mapping(str(folder), "/flags", "ro")
            .with_exposed_ports(SYNC_PORT, MANAGEMENT_PORT)
        )

    def address(self, port: int) -> str:
        return f"{self.container.get_container_host_ip()}:{self.container.get_exposed_port(port)}"

    def is_ready(self) -> bool:
        try:
            return httpx.get(f"http://{self.address(MANAGEMENT_PORT)}/readyz").is_success
        except httpx.TransportError:
            return False

    def give_meaning_to(self, percent: int) -> None:
        """What someone does by hand: changes the two numbers and saves."""
        flags = json.loads(FLAGS.read_text())
        flags["flags"]["search-by-meaning"]["targeting"]["fractional"] = [["on", percent], ["off", 100 - percent]]
        self._file.write_text(json.dumps(flags))


@pytest.fixture
def flagd() -> Iterator[Flagd]:
    with TemporaryDirectory() as folder:
        flagd = Flagd(Path(folder))
        with flagd.container:
            eventually(flagd.is_ready)
            yield flagd


type Search = Callable[[str | None], bool]


@contextmanager
def searching(identity: IdentityProvider, database_url: str, model: str, flags_address: str | None) -> Iterator[Search]:
    """Gives a function that tells whether a visitor finds a Product by its meaning."""
    service = RunningService(
        new_config(
            identity, database_url, embeddings_url=model, embeddings_model="stand-in", flags_address=flags_address
        )
    )
    try:
        with service.client(identity.token()) as admin, service.client() as client:
            category = new_category(admin)["id"]
            published(admin, category, name="Wool overcoat")

            def finds_by_meaning(visitor: str | None = None) -> bool:
                client.headers = httpx.Headers({"Visitor-Id": visitor} if visitor else {})
                assert browse(client, query="overcoat", categoryId=category)["totalCount"] == 1
                return bool(browse(client, query="winter", categoryId=category)["totalCount"])

            yield finds_by_meaning
    finally:
        service.stop()


def test_a_flag_is_turned_while_the_service_runs(
    identity: IdentityProvider, database_url: str, model: str, flagd: Flagd
) -> None:
    with searching(identity, database_url, model, flagd.address(SYNC_PORT)) as finds_by_meaning:
        # As the shop's file is now: on for everyone.
        eventually(lambda: finds_by_meaning("a"))
        flagd.give_meaning_to(0)
        eventually(lambda: not finds_by_meaning("a"))
        assert not finds_by_meaning(None)
        flagd.give_meaning_to(100)
        eventually(lambda: finds_by_meaning("a"))
        assert finds_by_meaning(None)


def test_a_flag_that_is_on_for_some_stays_the_same_for_each_visitor(
    identity: IdentityProvider, database_url: str, model: str, flagd: Flagd
) -> None:
    visitors = [f"visitor-{n}" for n in range(50)]
    flagd.give_meaning_to(0)
    with searching(identity, database_url, model, flagd.address(SYNC_PORT)) as finds_by_meaning:
        eventually(lambda: not finds_by_meaning("a"))
        flagd.give_meaning_to(30)
        eventually(lambda: any(finds_by_meaning(v) for v in visitors))
        some = {v for v in visitors if finds_by_meaning(v)}
        assert 5 <= len(some) <= 25
        assert {v for v in visitors if finds_by_meaning(v)} == some

        # Who has it keeps it when more get it.
        flagd.give_meaning_to(60)
        eventually(lambda: sum(finds_by_meaning(v) for v in visitors) > len(some))
        assert some < {v for v in visitors if finds_by_meaning(v)}


def test_the_last_flags_stay_while_flagd_is_away(
    identity: IdentityProvider, database_url: str, model: str, flagd: Flagd
) -> None:
    flagd.give_meaning_to(0)
    with searching(identity, database_url, model, flagd.address(SYNC_PORT)) as finds_by_meaning:
        eventually(lambda: not finds_by_meaning("a"))
        container = flagd.container.get_wrapped_container()
        container.stop()
        assert not finds_by_meaning("a")
        assert not finds_by_meaning("b")


def test_everything_is_on_when_flagd_never_came(identity: IdentityProvider, database_url: str, model: str) -> None:
    with searching(identity, database_url, model, f"127.0.0.1:{free_port()}") as finds_by_meaning:
        eventually(lambda: finds_by_meaning("a"))
