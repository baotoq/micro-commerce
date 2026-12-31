from collections.abc import Mapping
from dataclasses import dataclass, field


@dataclass(frozen=True)
class Config:
    host: str
    """The address to listen on."""
    port: int
    """Where the web app's requests arrive."""
    grpc_port: int
    """Where Cart and Checkout call."""
    database_url: str = field(repr=False)
    grpc_token: str = field(repr=False)
    """Proves that a gRPC call comes from one of the shop's services."""
    oidc_authority: str
    oidc_audience: str
    seed_categories: bool = False
    """Whether an empty shop starts with a few Categories, for development."""
    embeddings_url: str | None = None
    """Where a model that makes embeddings answers as OpenAI's API does. Without it, search only looks at words."""
    embeddings_model: str = ""
    flags_address: str | None = None
    """Where flagd gives out the feature flags, as host:port. Without it, everything is on."""


def read_config(env: Mapping[str, str]) -> Config:
    def text(name: str) -> str:
        if value := env.get(name):
            return value
        raise ValueError(f"{name} is not set")

    embeddings_url = env.get("EMBEDDINGS_URL") or None
    return Config(
        # Only this machine, unless a container says that others may reach it.
        host=env.get("HOST", "127.0.0.1"),
        port=int(text("PORT")),
        grpc_port=int(text("GRPC_PORT")),
        database_url=text("DATABASE_URL"),
        grpc_token=text("GRPC_TOKEN"),
        oidc_authority=text("OIDC_AUTHORITY"),
        oidc_audience=text("OIDC_AUDIENCE"),
        seed_categories=env.get("SEED_CATEGORIES") == "true",
        embeddings_url=embeddings_url,
        embeddings_model=text("EMBEDDINGS_MODEL") if embeddings_url else "",
        flags_address=env.get("FLAGS_ADDRESS") or None,
    )
