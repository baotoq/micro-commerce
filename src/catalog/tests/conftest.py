"""Starts the whole service on a real PostgreSQL, with an identity provider of its own that signs the tokens."""

import json
import socket
import threading
import time
from collections.abc import Iterator
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any, cast
from uuid import uuid4

import httpx
import jwt
import pytest
import uvicorn
from cryptography.hazmat.primitives.asymmetric.rsa import RSAPrivateKey, generate_private_key
from testcontainers.community.postgres import PostgresContainer

from catalog.config import Config
from catalog.service import create_service

AUDIENCE = "micro-commerce-api"
DATABASE = "pgvector/pgvector:1.0.0-pg18"
"""As in the AppHost."""


class IdentityProvider:
    """Stands in for Keycloak."""

    def __init__(self) -> None:
        self.key = new_key()
        public = json.loads(jwt.algorithms.RSAAlgorithm.to_jwk(self.key.public_key())) | {"kid": "test", "use": "sig"}
        provider = self

        class Handler(BaseHTTPRequestHandler):
            def do_GET(self) -> None:
                configuration = {"issuer": provider.issuer, "jwks_uri": f"{provider.address}/keys"}
                body = {"keys": [public]} if self.path == "/keys" else configuration
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.end_headers()
                self.wfile.write(json.dumps(body).encode())

            def log_message(self, *_: Any) -> None:
                pass

        self._server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.address = f"http://127.0.0.1:{self._server.server_port}"
        # Not where it is asked, as in a cluster.
        self.issuer = "https://identity.micro-commerce.test/realms/micro-commerce"
        threading.Thread(target=self._server.serve_forever, daemon=True).start()

    def token(self, *, key: RSAPrivateKey | None = None, **claims: Any) -> str:
        payload = {
            "sub": str(uuid4()),
            "iss": self.issuer,
            "aud": AUDIENCE,
            "exp": int(time.time()) + 300,
            "roles": ["admin"],
        } | claims
        return jwt.encode(payload, key or self.key, "RS256", headers={"kid": "test"})

    def stop(self) -> None:
        self._server.shutdown()


def new_key() -> RSAPrivateKey:
    return generate_private_key(public_exponent=65537, key_size=2048)


def free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return cast("int", s.getsockname()[1])


class RunningService:
    def __init__(self, config: Config) -> None:
        self.config = config
        self._server = uvicorn.Server(
            uvicorn.Config(create_service(config), host=config.host, port=config.port, log_config=None, lifespan="on")
        )
        self._thread = threading.Thread(target=self._server.run, daemon=True)
        self._thread.start()
        deadline = time.monotonic() + 30
        while not self._server.started:
            if not self._thread.is_alive() or time.monotonic() > deadline:
                raise RuntimeError("The service didn't start")
            time.sleep(0.02)

    def client(self, token: str | None = None) -> httpx.Client:
        headers = {"Authorization": f"Bearer {token}"} if token else {}
        return httpx.Client(base_url=f"http://127.0.0.1:{self.config.port}", headers=headers, timeout=30)

    def stop(self) -> None:
        self._server.should_exit = True
        self._thread.join(30)


@pytest.fixture(scope="session")
def database_url() -> Iterator[str]:
    with PostgresContainer(DATABASE, driver=None) as postgres:
        yield postgres.get_connection_url()


@pytest.fixture(scope="session")
def identity() -> Iterator[IdentityProvider]:
    provider = IdentityProvider()
    yield provider
    provider.stop()


def new_config(identity: IdentityProvider, database_url: str, **changes: Any) -> Config:
    settings: dict[str, Any] = {
        "host": "127.0.0.1",
        "port": free_port(),
        "grpc_port": free_port(),
        "database_url": database_url,
        "grpc_token": uuid4().hex,
        "oidc_authority": identity.address,
        "oidc_audience": AUDIENCE,
        "seed_categories": True,
    }
    return Config(**settings | changes)


@pytest.fixture(scope="session")
def service(database_url: str, identity: IdentityProvider) -> Iterator[RunningService]:
    running = RunningService(new_config(identity, database_url))
    yield running
    running.stop()


@pytest.fixture(scope="session")
def visitor(service: RunningService) -> Iterator[httpx.Client]:
    with service.client() as client:
        yield client


@pytest.fixture(scope="session")
def admin(service: RunningService, identity: IdentityProvider) -> Iterator[httpx.Client]:
    with service.client(identity.token()) as client:
        yield client
