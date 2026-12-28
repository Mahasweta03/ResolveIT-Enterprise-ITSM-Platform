import io
import zipfile

import pytest
from docx import Document
from fastapi.testclient import TestClient
from pypdf import PdfReader, PdfWriter

from app.config import Settings
from app.main import create_app
from app.services import extraction
from app.services.chunking import MAX_CHARS, chunk_blocks
from app.services.extraction import Block
from app.services.text import normalize

KEY = "test-key-that-is-at-least-32-characters"
URL = "/api/v1/documents/extract"


@pytest.fixture(scope="module")
def client() -> TestClient:
    settings = Settings(_env_file=None, api_key=KEY, environment="testing", max_document_bytes=200_000)
    return TestClient(create_app(settings), headers={"X-API-Key": KEY})


def make_pdf(pages: list[str]) -> bytes:
    objects = [b"<</Type/Catalog/Pages 2 0 R>>",
               f"<</Type/Pages/Count {len(pages)}/Kids[{' '.join(f'{4 + 2 * i} 0 R' for i in range(len(pages)))}]>>".encode(),
               b"<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>"]
    for i, text in enumerate(pages):
        lines = " T* ".join(f"({line}) Tj" for line in text.split("\n"))
        stream = f"BT /F1 12 Tf 14 TL 50 750 Td {lines} ET".encode()
        objects.append(f"<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]/Resources<</Font<</F1 3 0 R>>>>/Contents {5 + 2 * i} 0 R>>".encode())
        objects.append(b"<</Length %d>>stream\n%s\nendstream" % (len(stream), stream))
    out, offsets = b"%PDF-1.4\n", []
    for number, body in enumerate(objects, start=1):
        offsets.append(len(out))
        out += b"%d 0 obj%s\nendobj\n" % (number, body)
    start = len(out)
    out += b"xref\n0 %d\n0000000000 65535 f \n" % (len(objects) + 1) + b"".join(b"%010d 00000 n \n" % o for o in offsets)
    return out + b"trailer<</Size %d/Root 1 0 R>>\nstartxref\n%d\n%%%%EOF" % (len(objects) + 1, start)


def post(client, data: bytes, file_type: str):
    return client.post(URL, params={"file_type": file_type}, content=data)


def test_pdf_keeps_page_numbers(client):
    long_page = "\n".join(f"Second page sentence number {i} about the network gateway." for i in range(40))
    response = post(client, make_pdf(["VPN ACCESS\nOpen the client.", long_page, "Third page text."]), "pdf")
    assert response.status_code == 200, response.text
    body = response.json()
    assert body["page_count"] == 3
    chunks = body["chunks"]
    assert [c["index"] for c in chunks] == list(range(len(chunks)))
    assert (chunks[0]["page_number"], chunks[0]["metadata"]["section"]) == (1, "VPN ACCESS")
    assert chunks[-1]["metadata"]["page_end"] == 3
    assert 2 in {c["page_number"] for c in chunks}


def test_docx_reads_headings_tables_and_metadata(client):
    document = Document()
    document.core_properties.title, document.core_properties.author = "Reset guide", "IT Team"
    document.add_heading("Password reset", level=1)
    document.add_paragraph("Open the portal. " * 20)
    document.add_heading("Contacts", level=1)
    table = document.add_table(rows=1, cols=2)
    table.cell(0, 0).text, table.cell(0, 1).text = "Service desk", "Ext 100"
    buffer = io.BytesIO()
    document.save(buffer)
    body = post(client, buffer.getvalue(), "docx").json()
    assert body["metadata"] == {"title": "Reset guide", "author": "IT Team"}
    assert [c["metadata"]["section"] for c in body["chunks"]] == ["Password reset", "Contacts"]
    assert "Service desk | Ext 100" in body["chunks"][1]["text"]
    assert body["page_count"] is None and body["chunks"][0]["page_number"] is None


@pytest.mark.parametrize("encoding", ["utf-8", "utf-8-sig", "utf-16", "cp1252"])
def test_txt_encodings(client, encoding):
    assert post(client, "Café policy".encode(encoding), "txt").json()["chunks"][0]["text"] == "Café policy"


def encrypted_pdf() -> bytes:
    writer = PdfWriter(clone_from=PdfReader(io.BytesIO(make_pdf(["Secret"]))))
    writer.encrypt("pw", algorithm="RC4-128")
    buffer = io.BytesIO()
    writer.write(buffer)
    return buffer.getvalue()


@pytest.mark.parametrize("data,file_type,expected", [
    (b"%PDF-1.4 broken", "pdf", "damaged"),
    (b"PK\x03\x04 broken", "docx", "damaged"),
    (make_pdf([""]), "pdf", "OCR"),
    (b"  \n ", "txt", "No readable text"),
    (encrypted_pdf(), "pdf", "password protected"),
])
def test_unusable_files_explain_why(client, data, file_type, expected):
    response = post(client, data, file_type)
    assert response.status_code == 422
    assert response.json()["error"] == "document_error"
    assert expected in response.json()["message"]


def test_docx_zip_bomb_is_rejected_before_parsing(client, monkeypatch):
    monkeypatch.setattr(extraction, "MAX_UNZIPPED_BYTES", 1000)
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w", zipfile.ZIP_DEFLATED) as archive:
        archive.writestr("word/document.xml", b"0" * 5000)
    assert "too large when unpacked" in post(client, buffer.getvalue(), "docx").json()["message"]


def test_limits_and_authentication(client):
    assert post(client, b"a" * 200_001, "txt").status_code == 413
    assert post(client, b"text", "exe").json()["error"] == "validation_error"
    assert client.post(URL, params={"file_type": "txt"}, content=b"x", headers={"X-API-Key": "no"}).status_code == 401


def test_normalize():
    assert normalize("connec-\ntion  is\tﬁne\x00\u00ad\r\n\r\n\r\n\r\nnext") == "connection is fine\n\nnext"


def test_chunks_respect_the_limit_and_lose_no_text():
    sentences = [f"Sentence {i} explains one step of the recovery process." for i in range(200)]
    blocks = [Block(" ".join(sentences), page=1), Block("x" * (MAX_CHARS * 2 + 5), page=2)]
    chunks = chunk_blocks(blocks)
    assert all(0 < len(c.text) <= MAX_CHARS for c in chunks)
    joined = "\n".join(c.text for c in chunks)
    assert all(sentence in joined for sentence in sentences)
    assert joined.count("x") >= MAX_CHARS * 2 + 5


def test_consecutive_chunks_overlap_but_sections_do_not():
    text = " ".join(f"Alpha step {i} is complete." for i in range(120))
    chunks = chunk_blocks([Block("One", heading=True), Block(text), Block("Two", heading=True), Block("Beta text.")])
    first_end = chunks[0].text.rsplit(". ", 1)[-1]
    assert first_end in chunks[1].text
    assert chunks[-1].text == "Two\n\nBeta text."
    assert chunks[-1].metadata.section == "Two"


def test_numbered_steps_are_not_headings(client):
    body = post(client, b"1. Restart the server\n2. Check the log", "txt").json()
    assert body["chunks"][0]["metadata"]["section"] is None
