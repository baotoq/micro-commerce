import asyncio
import logging
from collections.abc import AsyncIterator
from contextlib import asynccontextmanager

from fastapi import FastAPI

from catalog.auth import Auth
from catalog.config import Config
from catalog.database import connect, migrate
from catalog.grpc_api import CatalogService, serve
from catalog.http import add_routes
from catalog.problems import answer_problems
from catalog.seed import seed_categories

log = logging.getLogger(__name__)


def create_service(config: Config) -> FastAPI:
    """The whole service. Its gRPC server starts and stops together with the web server that runs it."""

    @asynccontextmanager
    async def lifespan(app: FastAPI) -> AsyncIterator[None]:
        await asyncio.to_thread(migrate, config.database_url)
        engine, sessions = connect(config.database_url)
        if config.seed_categories:
            await seed_categories(sessions)
        app.state.sessions = sessions
        app.state.auth = Auth(config.oidc_authority, config.oidc_audience)
        grpc_server = serve(config.host, config.grpc_port, CatalogService(sessions, config.grpc_token))
        await grpc_server.start()
        log.info("Listening on %d, and for gRPC on %d", config.port, config.grpc_port)
        try:
            yield
        finally:
            # Finishes what is under way.
            await grpc_server.stop(grace=5)
            await engine.dispose()

    # The interactive pages load scripts from elsewhere, so only the document itself is served.
    app = FastAPI(title="Catalog", lifespan=lifespan, docs_url=None, redoc_url=None)
    answer_problems(app)
    add_routes(app)
    return app
