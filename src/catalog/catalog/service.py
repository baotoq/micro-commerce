import asyncio
import logging
from collections.abc import AsyncIterator
from contextlib import asynccontextmanager, suppress

from fastapi import FastAPI

from catalog.auth import Auth
from catalog.config import Config
from catalog.database import Sessions, connect, migrate
from catalog.flags import Flags
from catalog.grpc_api import CatalogService, serve
from catalog.http import add_routes
from catalog.meaning import Embeddings, Indexer
from catalog.openapi import describe
from catalog.problems import answer_problems
from catalog.seed import seed_categories

log = logging.getLogger(__name__)


@asynccontextmanager
async def _indexing(app: FastAPI, sessions: Sessions, embeddings: Embeddings | None) -> AsyncIterator[None]:
    app.state.indexer = None
    if embeddings is None:
        yield
        return
    app.state.indexer = Indexer(sessions, embeddings)
    task = asyncio.create_task(app.state.indexer.run())
    try:
        yield
    finally:
        task.cancel()
        with suppress(asyncio.CancelledError):
            await task
        await embeddings.close()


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
        embeddings = Embeddings(config.embeddings_url, config.embeddings_model) if config.embeddings_url else None
        app.state.embeddings = embeddings
        app.state.flags = Flags(config.flags_address)
        grpc_server = serve(config.host, config.grpc_port, CatalogService(sessions, config.grpc_token))
        await grpc_server.start()
        log.info("Listening on %d, and for gRPC on %d", config.port, config.grpc_port)
        try:
            async with _indexing(app, sessions, embeddings):
                yield
        finally:
            # Finishes what is under way.
            await grpc_server.stop(grace=5)
            app.state.flags.close()
            await engine.dispose()

    # The interactive pages load scripts from elsewhere, so only the document itself is served.
    app = FastAPI(
        title="Catalog",
        version="1.0.0",
        lifespan=lifespan,
        docs_url=None,
        redoc_url=None,
        generate_unique_id_function=lambda route: route.name,
    )
    answer_problems(app)
    add_routes(app)
    describe(app)
    return app
