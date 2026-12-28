"""Structure-aware chunking.

Chunks follow headings, then paragraphs, then sentences, so each one covers a coherent
passage. No embedding model is involved.
"""

import re
from dataclasses import dataclass

from app.schemas.documents import ChunkMetadata, DocumentChunk
from app.services.extraction import Block

MAX_CHARS = 1800  # Roughly 450 tokens of English.
OVERLAP_CHARS = 200
# A heading starts a new chunk only once the current one has this much text.
MIN_CHARS_BEFORE_HEADING = 200

_SENTENCE_END = re.compile(r"(?<=[.!?])\s+|\n")


@dataclass
class _Piece:
    text: str
    page: int | None
    separator: str
    heading: bool = False


def chunk_blocks(blocks: list[Block]) -> list[DocumentChunk]:
    chunks: list[DocumentChunk] = []
    current: list[_Piece] = []
    section: str | None = None
    chunk_section: str | None = None

    def size() -> int:
        return sum(len(piece.text) + len(piece.separator) for piece in current)

    def emit() -> None:
        text = "".join((piece.separator if i else "") + piece.text for i, piece in enumerate(current))
        chunks.append(DocumentChunk(
            index=len(chunks), text=text, page_number=current[0].page,
            metadata=ChunkMetadata(section=chunk_section, page_end=current[-1].page, character_count=len(text))))

    for piece in _pieces(blocks):
        if piece.heading:
            section = piece.text[:200]
            if size() >= MIN_CHARS_BEFORE_HEADING:
                emit()
                current = []
        elif current and size() + len(piece.separator) + len(piece.text) > MAX_CHARS:
            emit()
            current = _overlap(current)
            chunk_section = section
            if size() + len(piece.separator) + len(piece.text) > MAX_CHARS:
                current = []
        if not current:
            chunk_section = section
        current.append(piece)
    if current:
        emit()
    return chunks


def _pieces(blocks: list[Block]):
    for block in blocks:
        if block.heading or len(block.text) <= MAX_CHARS // 2:
            yield _Piece(block.text[:MAX_CHARS], block.page, "\n\n", block.heading)
            continue
        separator = "\n\n"
        for sentence in filter(None, _SENTENCE_END.split(block.text)):
            for part in _split_long(sentence):
                yield _Piece(part, block.page, separator)
                separator = " "


def _split_long(text: str) -> list[str]:
    """Split a single oversized sentence at a space, or anywhere if it has none."""
    parts = []
    while len(text) > MAX_CHARS:
        cut = text.rfind(" ", 1, MAX_CHARS)
        cut = cut if cut > 0 else MAX_CHARS
        parts.append(text[:cut])
        text = text[cut:].lstrip()
    return [*parts, text] if text else parts


def _overlap(pieces: list[_Piece]) -> list[_Piece]:
    """Repeat the last few sentences, so text split between two chunks keeps its context."""
    kept: list[_Piece] = []
    total = 0
    for piece in reversed(pieces):
        total += len(piece.text) + len(piece.separator)
        if piece.heading or total > OVERLAP_CHARS:
            break
        kept.insert(0, piece)
    return kept
