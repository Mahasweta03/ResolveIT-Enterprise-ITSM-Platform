import json

import httpx
import pytest
from fastapi.testclient import TestClient
from pydantic import BaseModel, ValidationError

from app.config import Settings
from app.main import create_app
from app.services import qdrant_status

KEY = "test-key-that-is-at-least-32-characters"
AUTH = {"X-API-Key": KEY}


def make_client(environment: str = "testing") -> TestClient:
    settings = Settings(_env_file=None, api_key=KEY, environment=environment, qdrant_url="http://qdrant.test")
    app = create_app(settings)

    class Body(BaseModel):
        count: int

    @app.post("/test/validate")
    def validate(body: Body):
        return body

    @app.get("/test/crash")
    def crash():
        raise RuntimeError("internal detail")

    return TestClient(app, raise_server_exceptions=False)


@pytest.fixture
def client() -> TestClient:
    return make_client()


def stub_qdrant(monkeypatch, handler):
    real = httpx.AsyncClient
    monkeypatch.setattr(qdrant_status.httpx, "AsyncClient",
                        lambda **kwargs: real(transport=httpx.MockTransport(handler), **kwargs))


def test_health_is_public(client):
    response = client.get("/api/v1/health")
    assert response.status_code == 200
    assert response.json()["status"] == "healthy"


@pytest.mark.parametrize("headers", [{}, {"X-API-Key": "wrong"}, {"X-API-Key": KEY + "x"}])
def test_status_rejects_missing_or_wrong_key(client, headers):
    response = client.get("/api/v1/system/status", headers=headers)
    assert response.status_code == 401
    assert response.json()["error"] == "authentication_error"
    assert response.json()["request_id"] == response.headers["X-Request-ID"]


def test_unknown_paths_also_require_the_key(client):
    assert client.get("/nope").status_code == 401
    response = client.get("/nope", headers=AUTH)
    assert response.status_code == 404
    assert response.json()["error"] == "http_error"


@pytest.mark.parametrize("code,expected", [(200, "available"), (401, "unauthorized"), (500, "unavailable")])
def test_status_reports_qdrant(client, monkeypatch, code, expected):
    stub_qdrant(monkeypatch, lambda request: httpx.Response(code))
    response = client.get("/api/v1/system/status", headers=AUTH)
    assert response.status_code == 200
    assert response.json()["qdrant"] == expected


def test_status_survives_qdrant_being_down(client, monkeypatch):
    def refuse(request):
        raise httpx.ConnectError("refused")

    stub_qdrant(monkeypatch, refuse)
    response = client.get("/api/v1/system/status", headers=AUTH)
    assert response.status_code == 200
    assert response.json()["qdrant"] == "unavailable"


def test_validation_error_names_the_field_but_not_the_value(client):
    response = client.post("/test/validate", headers=AUTH, json={"count": "private-value"})
    assert response.status_code == 422
    assert response.json()["details"][0]["field"] == "body.count"
    assert "private-value" not in response.text


def test_unhandled_error_hides_detail_and_keeps_request_id(client):
    response = client.get("/test/crash", headers={**AUTH, "X-Request-ID": "trace-1"})
    assert response.status_code == 500
    assert response.headers["X-Request-ID"] == "trace-1"
    assert "internal detail" not in response.text


def test_valid_request_id_is_kept_and_unsafe_one_replaced(client):
    assert client.get("/api/v1/health", headers={"X-Request-ID": "abc-1"}).headers["X-Request-ID"] == "abc-1"
    assert client.get("/api/v1/health", headers={"X-Request-ID": "a b{}"}).headers["X-Request-ID"] != "a b{}"


def test_request_log_is_json_and_omits_the_key(capsys):
    client = make_client()
    client.get("/api/v1/health", headers={**AUTH, "X-Request-ID": "log-1"})
    output = capsys.readouterr().out
    entries = [json.loads(line) for line in output.splitlines()]
    entry = next(e for e in entries if e["event"] == "request_completed")
    assert (entry["request_id"], entry["status_code"]) == ("log-1", 200)
    assert KEY not in output


def test_docs_only_in_development():
    assert make_client().get("/api/v1/docs", headers=AUTH).status_code == 404
    assert make_client("development").get("/api/v1/docs").status_code == 200


@pytest.mark.parametrize("key", [None, "too-short"])
def test_startup_requires_a_strong_key(monkeypatch, key):
    monkeypatch.delenv("API_KEY", raising=False)
    values = {} if key is None else {"api_key": key}
    with pytest.raises(ValidationError) as error:
        Settings(_env_file=None, **values)
    assert "too-short" not in str(error.value)


def test_usage_is_added_up_for_each_request_and_returned_as_numbers():
    import asyncio

    from starlette.applications import Starlette
    from starlette.responses import PlainTextResponse
    from starlette.routing import Route

    from app.middleware import RequestIDMiddleware
    from app.utils import usage

    async def work(_request):
        usage.add(input_tokens=5, language_model_calls=1)
        with pytest.raises(RuntimeError):
            async with usage.timed("embedding_ms"):
                await asyncio.sleep(0.03)
                raise RuntimeError
        usage.add(input_tokens=2)
        return PlainTextResponse("ok")

    app = Starlette(routes=[Route("/", work)])
    app.add_middleware(RequestIDMiddleware)
    client = TestClient(app)
    for _ in range(2):  # The second request starts at zero again.
        used = json.loads(client.get("/").headers["X-AI-Usage"])
        assert (used["input_tokens"], used["language_model_calls"], used["output_tokens"]) == (7, 1, 0)
        assert used["embedding_ms"] >= 20
    usage.add(input_tokens=1)  # Outside a request, nothing happens.
