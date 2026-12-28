"""Adds up what one request spent on embeddings, the vector database and the language model.

The totals go back to the ASP.NET Core API in a response header. They hold numbers only, never text.
"""

import json
import time
from contextlib import asynccontextmanager, contextmanager
from contextvars import ContextVar
from dataclasses import asdict, dataclass

HEADER = "X-AI-Usage"


@dataclass
class Usage:
    embedding_ms: float = 0
    embedding_tokens: int = 0
    vector_search_ms: float = 0
    language_model_ms: float = 0
    language_model_calls: int = 0
    input_tokens: int = 0
    output_tokens: int = 0

    def to_header(self) -> str:
        return json.dumps({name: round(value) for name, value in asdict(self).items()}, separators=(",", ":"))


_current: ContextVar[Usage | None] = ContextVar("usage", default=None)


@contextmanager
def collect():
    used = Usage()
    token = _current.set(used)
    try:
        yield used
    finally:
        _current.reset(token)


def add(**amounts: float) -> None:
    """Does nothing outside a request."""
    if (used := _current.get()) is not None:
        for name, amount in amounts.items():
            setattr(used, name, getattr(used, name) + amount)


@asynccontextmanager
async def timed(name: str):
    """Failed calls count too: a slow failure is still slow."""
    started = time.perf_counter()
    try:
        yield
    finally:
        add(**{name: (time.perf_counter() - started) * 1000})
