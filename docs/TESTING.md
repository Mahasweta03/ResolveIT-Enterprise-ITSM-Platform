# Testing guide

## Automatic tests

```powershell
dotnet test ResolveIT.sln           # API and permissions, with a database in memory
cd ai-service
py -3.11 -m venv .venv
.venv\Scripts\python -m pip install -r requirements-dev.txt
.venv\Scripts\python -m pytest      # AI service, without a language model
cd ../resolveit-client
npm run lint
npm run build                       # Also checks the types
```

The website has no automatic interface tests.

## Whole system

`tests/e2e/run.py` tests a complete Docker Compose deployment from outside: document upload, assistant, past incidents, work notes, sharing between teams, all roles, and the deployment itself. It uses real SQL Server, Qdrant and embeddings. The language model is a **script** that copies sentences from the sources, so the test says nothing about the quality of real answers.

The test deployment has its own data volumes and ports, so it does not touch your data. It needs about 2 GB of free memory.

```powershell
# Terminal 1: stand-in for OpenAI. The first start downloads a 70 MB model.
pip install fastapi uvicorn fastembed
cd tests/e2e
python -m uvicorn openai_stand_in:app --port 8301

# Terminal 2, from the main folder
$compose = "-p","resolveit-e2e","--env-file","tests/e2e/e2e.env","-f","docker-compose.yml","-f","tests/e2e/docker-compose.e2e.yml"
docker compose @compose up -d --build --wait
docker compose @compose run --rm --no-deps -e ASPNETCORE_ENVIRONMENT=Development api --seed-demo-data RsolveIT_DB_2
ai-service\.venv\Scripts\python tests/e2e/run.py

# Is the data still there when the containers are replaced?
docker compose @compose up -d --force-recreate --wait
ai-service\.venv\Scripts\python tests/e2e/run.py restarted

# Remove the test deployment and its data
docker compose @compose down -v
```

## With the real language model

Tests marked `live` call Groq and a real Qdrant server. They check that questions find the right text by meaning, and that answers are grounded in it. They count towards the daily limit and remove their own collections:

```powershell
cd ai-service
$env:RUN_LIVE_TESTS = "1"
$env:LLM_API_KEY = "<your key>"
$env:QDRANT_API_KEY = "<QDRANT_API_KEY from .env>"
$env:API_KEY = "any-value-of-at-least-32-characters"
.venv\Scripts\python -m pytest -m live
```

[RAG_EVALUATION.md](RAG_EVALUATION.md) measures the quality of search and answers.
