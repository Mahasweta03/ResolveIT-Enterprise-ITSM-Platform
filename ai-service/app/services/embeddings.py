"""Embeddings from a small model inside this service, or from OpenAI."""

import asyncio
from typing import Protocol

import openai
import structlog

from app.config import Settings
from app.services.errors import DependencyError
from app.services.openai_errors import translate_openai_error
from app.utils import usage

logger = structlog.stdlib.get_logger("app.embeddings")


class Embedder(Protocol):
    dimensions: int

    @property
    def version(self) -> str:
        """Vectors are only comparable when the version is the same."""

    async def embed(self, texts: list[str]) -> list[list[float]]: ...

    async def close(self) -> None: ...


class LocalEmbedder:
    """Runs the model on the processor. No text leaves this service."""

    def __init__(self, settings: Settings):
        self._name = settings.embedding_model
        self.dimensions = settings.embedding_dimensions
        self._model = None
        self._lock = asyncio.Lock()

    @property
    def version(self) -> str:
        return f"{self._name}@{self.dimensions}"

    def _run(self, texts: list[str]) -> list[list[float]]:
        if self._model is None:
            from fastembed import TextEmbedding  # Slow to import, and not needed with OpenAI.
            self._model = TextEmbedding(self._name, threads=2)
        # Small batches keep the memory low when texts are long.
        return [vector.tolist() for vector in self._model.embed(texts, batch_size=4)]

    async def embed(self, texts: list[str]) -> list[list[float]]:
        try:
            # One at a time: parallel runs would need much more memory and would not be faster.
            async with usage.timed("embedding_ms"), self._lock:
                vectors = await asyncio.to_thread(self._run, texts)
        except Exception as error:
            logger.error("embedding_failed", error_type=type(error).__name__)
            raise DependencyError("The local embedding model could not be used.") from error
        if len(vectors) != len(texts) or any(len(vector) != self.dimensions for vector in vectors):
            raise DependencyError("The local model returned an unexpected embedding size. Check EMBEDDING_DIMENSIONS.")
        logger.info("embeddings_created", count=len(texts), model=self._name)
        return vectors

    async def close(self) -> None:
        self._model = None


class OpenAIEmbedder:
    def __init__(self, settings: Settings, client: openai.AsyncOpenAI | None = None):
        self._model = settings.embedding_model
        self.dimensions = settings.embedding_dimensions
        key = settings.openai_api_key.get_secret_value() if settings.openai_api_key else ""
        # The SDK retries rate limits, timeouts and server errors, with increasing delays.
        self._client = client or (openai.AsyncOpenAI(api_key=key, timeout=30, max_retries=3) if key else None)

    @property
    def version(self) -> str:
        return f"{self._model}@{self.dimensions}"

    async def embed(self, texts: list[str]) -> list[list[float]]:
        if self._client is None:
            raise DependencyError("The OpenAI API key is not configured.")
        # Only the text-embedding-3 models accept a size.
        options = {"dimensions": self.dimensions} if self._model.startswith("text-embedding-3") else {}
        try:
            async with usage.timed("embedding_ms"):
                response = await self._client.embeddings.create(model=self._model, input=texts, **options)
        except openai.OpenAIError as error:
            logger.warning("embedding_failed", error_type=type(error).__name__,
                           status_code=getattr(error, "status_code", None), code=getattr(error, "code", None))
            raise translate_openai_error(error, self._model) from error
        vectors = [item.embedding for item in sorted(response.data, key=lambda item: item.index)]
        if len(vectors) != len(texts) or any(len(vector) != self.dimensions for vector in vectors):
            raise DependencyError("OpenAI returned an unexpected embedding size. Check EMBEDDING_DIMENSIONS.")
        usage.add(embedding_tokens=response.usage.total_tokens)
        logger.info("embeddings_created", count=len(texts), tokens=response.usage.total_tokens, model=self._model)
        return vectors

    async def close(self) -> None:
        if self._client is not None:
            await self._client.close()


def create_embedder(settings: Settings) -> Embedder:
    return OpenAIEmbedder(settings) if settings.embedding_provider == "openai" else LocalEmbedder(settings)
