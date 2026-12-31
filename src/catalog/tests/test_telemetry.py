import asyncio

import httpx
import pytest
from fastapi import FastAPI
from opentelemetry.sdk.trace import TracerProvider
from opentelemetry.sdk.trace.export import SimpleSpanProcessor
from opentelemetry.sdk.trace.export.in_memory_span_exporter import InMemorySpanExporter
from sqlalchemy import text
from sqlalchemy.exc import DBAPIError

from catalog.database import connect
from catalog.telemetry import trace_requests


def test_a_trace_has_the_route_but_not_what_was_searched_for() -> None:
    app = FastAPI()

    @app.get("/api/shop/products")
    def search(query: str) -> str:
        return query

    sent = InMemorySpanExporter()
    tracing = TracerProvider()
    tracing.add_span_processor(SimpleSpanProcessor(sent))
    trace_requests(app, tracing)

    async def ask() -> httpx.Response:
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app), base_url="http://catalog") as client:
            return await client.get("/api/shop/products", params={"query": "secret gift"})

    assert asyncio.run(ask()).json() == "secret gift"
    [span] = sent.get_finished_spans()
    assert span.attributes is not None
    assert span.attributes["http.route"] == "/api/shop/products"
    assert "secret" not in span.to_json()
    assert "query" not in span.to_json()


@pytest.mark.integration
def test_an_error_of_the_database_does_not_say_what_was_searched_for(database_url: str) -> None:
    async def fail() -> None:
        engine, sessions = connect(database_url)
        try:
            async with sessions() as session:
                await session.execute(text("SELECT * FROM missing WHERE name = :name"), {"name": "secret gift"})
        finally:
            await engine.dispose()

    failing = fail()
    with pytest.raises(DBAPIError) as error:
        asyncio.run(failing)
    assert "missing" in str(error.value)
    assert "secret" not in str(error.value)
