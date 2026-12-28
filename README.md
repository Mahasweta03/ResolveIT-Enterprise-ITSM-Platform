# ResolveIT

ResolveIT is a production-style IT Incident and SLA Management platform built with ASP.NET Core 8, Entity Framework Core, SQL Server/Identity, SignalR, React, TypeScript, and Vite.

## Features

- Sign-in with four roles, incidents, problems, changes, SLA monitoring, notifications and reports
- Knowledge base with approval, and answers with citations, using Qdrant, a local search model and Groq (or OpenAI)
- Similar incidents, AI investigation of incidents, and a dashboard about recurring problems
- Redaction of tickets and work notes, audit history, AI monitoring, feedback and quality measurement

## Demo

- API: `http://localhost:5156`
- Swagger: `http://localhost:5156/swagger`
- UI: `http://localhost:5173`
- Local admin credentials are supplied through .NET User Secrets; see [docs/SETUP.md](docs/SETUP.md).

## Architecture

The solution follows Clean Architecture:

- `ResolveIT.Domain`: entities and enums
- `ResolveIT.Application`: DTO contracts
- `ResolveIT.Infrastructure`: EF Core database context
- `ResolveIT.Api`: REST API, Identity, JWT, controllers, and SignalR
- `resolveit-client`: React/TypeScript UI
- `ai-service`: internal Python service for text extraction, search and answers

Dependencies point inward; Domain has no dependency on infrastructure or API code.

## Quick start

With Docker, after creating `.env` as described in [docs/DOCKER.md](docs/DOCKER.md):

```powershell
docker compose up -d --build
```

Without Docker, follow [docs/SETUP.md](docs/SETUP.md).

## Documentation

| Guide | Content |
|---|---|
| [Architecture](docs/ARCHITECTURE.md) | Parts of the system and how they work together |
| [Local setup](docs/SETUP.md) | Running it on a development computer, demo data |
| [Android app](docs/MOBILE.md) | Building the app and trying it on a phone |
| [Docker](docs/DOCKER.md) | Docker Compose and all settings |
| [Deployment](docs/DEPLOYMENT.md) | HTTPS, backups, updates, checklist |
| [Testing](docs/TESTING.md) | All test suites |
| [API](docs/API.md) | Endpoints and who may call them |
| [Database](docs/DATABASE.md), [ERD](docs/ERD.md) | Tables, relations, migrations |
| [RAG workflow](docs/RAG.md) | Knowledge base, answers, assistant, investigation, dashboard |
| [Security and permissions](docs/SECURITY.md) | Roles, access checks, audit |
| [Redaction](docs/REDACTION.md) | What is removed before text goes to the language model |
| [Known limitations](docs/LIMITATIONS.md) | Read this before production use |
| [AI security review](docs/AI_SECURITY_REVIEW.md), [RAG evaluation](docs/RAG_EVALUATION.md), [secret rotation](docs/SECRET_ROTATION.md) | Results and procedures |

## Security

Never commit production secrets. See [docs/SECRET_ROTATION.md](docs/SECRET_ROTATION.md) for credentials that were committed earlier. Use environment variables or a secret manager. JWT signing keys are required from User Secrets or a production secret store. The API stores its short-lived JWT in an HttpOnly cookie, and passwords are hashed by ASP.NET Core Identity. Roles are enforced on backend actions, not only in React.
