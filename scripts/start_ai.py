"""Starts Qdrant and the AI service on Windows without Docker. See docs/SETUP.md for the installation.

    py -3.11 scripts/start_ai.py

The keys come from .env in the main folder. Keep the window open. Ctrl+C stops both.
"""

import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BASE = Path(os.environ["LOCALAPPDATA"]) / "ResolveIT" / "ai"
QDRANT = BASE / "qdrant-1.21.0" / "qdrant.exe"  # The same version as in docker-compose.yml
PYTHON = BASE / "venv" / "Scripts" / "python.exe"
AI_SETTINGS = ("LLM_PROVIDER", "LLM_API_KEY", "LLM_MODEL", "EMBEDDING_PROVIDER", "EMBEDDING_MODEL", "EMBEDDING_DIMENSIONS", "OPENAI_API_KEY")


def read_env() -> dict[str, str]:
    lines = (ROOT / ".env").read_text(encoding="utf-8").splitlines()
    pairs = (line.split("=", 1) for line in lines if "=" in line and not line.lstrip().startswith("#"))
    return {name.strip(): value.strip().strip("\"'") for name, value in pairs}


def main() -> int:
    for program in (QDRANT, PYTHON):
        if not program.exists():
            sys.exit(f"{program} is missing. See docs/SETUP.md.")
    values = read_env()
    for name in ("AI_SERVICE_API_KEY", "QDRANT_API_KEY"):
        if not values.get(name):
            sys.exit(f"Set {name} in .env. See docs/DOCKER.md.")

    # Both programs listen on this computer only.
    qdrant = subprocess.Popen([QDRANT], cwd=BASE, env=os.environ | {
        "QDRANT__SERVICE__HOST": "127.0.0.1",
        "QDRANT__SERVICE__API_KEY": values["QDRANT_API_KEY"],
        "QDRANT__SERVICE__ENABLE_STATIC_CONTENT": "false",
        "QDRANT__TELEMETRY_DISABLED": "true",
        "QDRANT__STORAGE__STORAGE_PATH": str(BASE / "qdrant-storage"),
        "QDRANT__STORAGE__SNAPSHOTS_PATH": str(BASE / "qdrant-snapshots"),
    })
    try:
        return subprocess.call(
            [PYTHON, "-m", "uvicorn", "app.main:create_app", "--factory", "--host", "127.0.0.1", "--port", "8000"],
            cwd=ROOT / "ai-service",
            env=os.environ | {name: values[name] for name in AI_SETTINGS if values.get(name)} | {
                "ENVIRONMENT": "development",
                "API_KEY": values["AI_SERVICE_API_KEY"],
                "QDRANT_API_KEY": values["QDRANT_API_KEY"],
                "QDRANT_URL": "http://127.0.0.1:6333",
                "FASTEMBED_CACHE_PATH": str(BASE / "models"),
                "HF_HUB_DISABLE_XET": "1",
            })
    except KeyboardInterrupt:
        return 0
    finally:
        qdrant.terminate()


if __name__ == "__main__":
    sys.exit(main())
