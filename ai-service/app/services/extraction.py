"""Text extraction for PDF, DOCX and TXT files."""

import io
import re
import zipfile
from dataclasses import dataclass, field

import structlog
from docx import Document
from docx.table import Table
from pypdf import PdfReader

from app.schemas.documents import ExtractedMetadata, FileType
from app.services.errors import DocumentError
from app.services.text import normalize

MAX_PAGES = 1000
MAX_CHARACTERS = 2_000_000
MAX_UNZIPPED_BYTES = 200 * 1024 * 1024
MAX_ZIP_ENTRIES = 5000

logger = structlog.stdlib.get_logger("app.extraction")

# Markdown headings, multi-level numbers ("2.1 Setup") and capitals ("SCOPE AND PURPOSE").
# A single number is not enough: "1. Restart the server" is usually a step in a procedure.
_HEADING = re.compile(r"#{1,6} \S.*|\d+(\.\d+)+\.? [A-Z].*[^.;:,]|[A-Z][A-Z0-9 &/,()-]{3,}")


@dataclass
class Block:
    text: str
    page: int | None = None
    heading: bool = False


@dataclass
class Extraction:
    blocks: list[Block]
    page_count: int | None = None
    metadata: ExtractedMetadata = field(default_factory=ExtractedMetadata)


def extract(data: bytes, file_type: FileType) -> Extraction:
    try:
        result = {"pdf": _pdf, "docx": _docx, "txt": _txt}[file_type](data)
    except DocumentError:
        raise
    except Exception as error:
        # The parsers raise many exception types for damaged files. All mean the same thing here.
        logger.warning("document_unreadable", file_type=file_type, error_type=type(error).__name__)
        raise DocumentError("The file is damaged or is not a valid document.") from error
    characters = sum(len(block.text) for block in result.blocks)
    if characters == 0:
        raise DocumentError("No readable text was found. Scanned documents need OCR, which is not supported.")
    if characters > MAX_CHARACTERS:
        raise DocumentError(f"The document has more than {MAX_CHARACTERS:,} characters. Split it into smaller files.")
    return result


def _pdf(data: bytes) -> Extraction:
    reader = PdfReader(io.BytesIO(data))
    # Many PDFs are encrypted with an empty password, which any viewer opens without asking.
    if reader.is_encrypted and not reader.decrypt(""):
        raise DocumentError("The PDF is password protected. Upload a version without a password.")
    page_count = len(reader.pages)
    if page_count > MAX_PAGES:
        raise DocumentError(f"The PDF has more than {MAX_PAGES:,} pages. Split it into smaller files.")
    blocks = []
    for number, page in enumerate(reader.pages, start=1):
        blocks += _split_blocks(normalize(page.extract_text() or ""), number)
    info = reader.metadata
    return Extraction(blocks, page_count, _metadata(info.title, info.author) if info else ExtractedMetadata())


def _docx(data: bytes) -> Extraction:
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        entries = archive.infolist()
        if len(entries) > MAX_ZIP_ENTRIES or sum(entry.file_size for entry in entries) > MAX_UNZIPPED_BYTES:
            raise DocumentError("The document is too large when unpacked.")
    document = Document(io.BytesIO(data))
    blocks = []
    for item in document.iter_inner_content():
        if isinstance(item, Table):
            text = normalize("\n".join(_table_row(row) for row in item.rows))
            heading = False
        else:
            text = normalize(item.text)
            style = item.style.name if item.style is not None else ""
            heading = style == "Title" or style.startswith("Heading")
        if text:
            blocks.append(Block(text, heading=heading))
    # DOCX files do not store page numbers: Word works them out when it displays the file.
    properties = document.core_properties
    return Extraction(blocks, None, _metadata(properties.title, properties.author))


def _table_row(row) -> str:
    cells = []
    previous = None
    for cell in row.cells:
        if cell._tc is not previous:  # A merged cell is returned once per column it covers.
            cells.append(" ".join(cell.text.split()))
        previous = cell._tc
    return " | ".join(cells)


def _txt(data: bytes) -> Extraction:
    if data.startswith((b"\xff\xfe", b"\xfe\xff")):
        text = data.decode("utf-16")
    else:
        try:
            text = data.decode("utf-8-sig")
        except UnicodeDecodeError:
            text = data.decode("cp1252", errors="replace")
    return Extraction(_split_blocks(normalize(text), None))


def _split_blocks(text: str, page: int | None) -> list[Block]:
    """Split plain text into paragraphs and headings."""
    blocks: list[Block] = []
    lines: list[str] = []

    def flush():
        if lines:
            blocks.append(Block("\n".join(lines), page))
            lines.clear()

    for line in text.split("\n"):
        if not line:
            flush()
        elif len(line) <= 80 and _HEADING.fullmatch(line):
            flush()
            blocks.append(Block(line.lstrip("# "), page, heading=True))
        else:
            lines.append(line)
    flush()
    return blocks


def _metadata(title: str | None, author: str | None) -> ExtractedMetadata:
    def clean(value):
        return normalize(str(value))[:300] or None if value else None

    return ExtractedMetadata(title=clean(title), author=clean(author))
