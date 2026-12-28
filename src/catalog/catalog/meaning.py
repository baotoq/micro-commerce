"""Search by meaning. A model turns a text into an embedding: a list of numbers that says what the text is about, in any
language. Texts with a similar meaning get similar numbers, so "đồ mặc mùa đông" ends up near a wool overcoat.

The model runs in a process of its own. Search goes on without it, and then only looks at words.
"""

import asyncio
import logging

import httpx
from sqlalchemy import and_, func, select
from sqlalchemy.dialects.postgresql import insert
from sqlalchemy.exc import SQLAlchemyError

from catalog.database import EMBEDDING_SIZE, Sessions, meanings, products
from catalog.storefront import Meaning

log = logging.getLogger(__name__)

SEARCH_TIMEOUT = 3.0
"""A visitor doesn't wait longer. It is enough to load the model again after a quiet time."""
INDEX_TIMEOUT = 60.0
RETRY_AFTER = 15.0
BATCH_SIZE = 16
MAX_TEXT = 500
"""The model reads 2048 tokens, and a character is at most 4. The start of a description says what the Product is."""


class EmbeddingsUnavailableError(Exception):
    pass


class Embeddings:
    """Asks the model. The words around each text are those that EmbeddingGemma was trained with."""

    def __init__(self, url: str, model: str) -> None:
        self.model = model
        self._client = httpx.AsyncClient(base_url=url)

    async def of_search(self, text: str) -> Meaning | None:
        """None when the model doesn't answer in time."""
        try:
            [embedding] = await self._ask([f"task: search result | query: {text}"], SEARCH_TIMEOUT)
        except EmbeddingsUnavailableError as error:
            log.warning("Searching by words only: %s", error)
            return None
        return Meaning(self.model, embedding)

    async def of_products(self, texts: list[tuple[str, str | None]]) -> list[list[float]]:
        """Takes the name and description of each."""
        return await self._ask(
            [f"title: {name} | text: {(description or name)[: MAX_TEXT - len(name)]}" for name, description in texts],
            INDEX_TIMEOUT,
        )

    async def close(self) -> None:
        await self._client.aclose()

    async def _ask(self, texts: list[str], timeout_seconds: float) -> list[list[float]]:
        try:
            # httpx's own limit is for each step, not for all of them.
            async with asyncio.timeout(timeout_seconds):
                response = await self._client.post(
                    "/embeddings", json={"model": self.model, "input": texts}, timeout=timeout_seconds
                )
            response.raise_for_status()
            embeddings = [item["embedding"] for item in sorted(response.json()["data"], key=lambda item: item["index"])]
        except (httpx.HTTPError, TimeoutError, ValueError, KeyError, TypeError) as error:
            raise EmbeddingsUnavailableError(f"{type(error).__name__} {error}".strip()) from error
        if [len(e) for e in embeddings] != [EMBEDDING_SIZE] * len(texts):
            raise EmbeddingsUnavailableError(f"{self.model} doesn't give {EMBEDDING_SIZE} numbers for each text")
        return embeddings


class Indexer:
    """Keeps the meaning of every Product up to date, in the background. What is out of date is read from the database,
    so nothing is lost when the service stops or the model is away for a while.
    """

    def __init__(self, sessions: Sessions, embeddings: Embeddings) -> None:
        self._sessions = sessions
        self._embeddings = embeddings
        self._changed = asyncio.Event()

    def wake(self) -> None:
        self._changed.set()

    async def run(self) -> None:
        failing = False
        while True:
            self._changed.clear()
            try:
                done = BATCH_SIZE
                while done == BATCH_SIZE:
                    done = await self._index_some()
            except (EmbeddingsUnavailableError, SQLAlchemyError) as error:
                if not failing:
                    log.warning("Products can't be found by meaning yet, trying again: %s", error)
                failing = True
                await asyncio.sleep(RETRY_AFTER)
                continue
            if failing:
                log.info("Products can be found by meaning again")
            failing = False
            await self._changed.wait()

    async def _index_some(self) -> int:
        """Returns how many it did."""
        model = self._embeddings.model
        text_hash = func.md5(products.c.name + "\n" + func.coalesce(products.c.description, ""))
        is_current = and_(
            meanings.c.product_id == products.c.id, meanings.c.model == model, meanings.c.text_hash == text_hash
        )
        outdated = (
            select(products.c.id, products.c.name, products.c.description, text_hash.label("text_hash"))
            .where(~select(meanings.c.product_id).where(is_current).exists())
            .limit(BATCH_SIZE)
        )
        async with self._sessions() as session:
            rows = (await session.execute(outdated)).all()
        if not rows:
            return 0
        # No transaction stays open while the model works. A Product that changes meanwhile is out of date again.
        embeddings = await self._embeddings.of_products([(row.name, row.description) for row in rows])
        new = insert(meanings).values(
            [
                {"product_id": row.id, "model": model, "text_hash": row.text_hash, "embedding": embedding}
                for row, embedding in zip(rows, embeddings, strict=True)
            ]
        )
        async with self._sessions.begin() as session:
            await session.execute(
                new.on_conflict_do_update(
                    index_elements=[meanings.c.product_id],
                    set_={name: new.excluded[name] for name in ("model", "text_hash", "embedding")},
                )
            )
        return len(rows)
