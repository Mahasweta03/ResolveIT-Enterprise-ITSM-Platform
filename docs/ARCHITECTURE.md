# Architecture

```mermaid
flowchart LR
    B[Browser] -->|HTTPS, cookie| N[nginx: React app and proxy]
    N -->|/api, /hubs, /health| A[ASP.NET Core API]
    A --> S[(SQL Server)]
    A --> F[(Document files)]
    A -->|shared key| P[Python AI service]
    P --> Q[(Qdrant)]
    P -->|HTTPS| O[Groq or OpenAI]
```

| Part | Folder | Task |
|---|---|---|
| Website | `resolveit-client` | React and TypeScript. nginx serves it and forwards API calls, so browsers need only one address. |
| API | `src/ResolveIT.Api` | Endpoints, sign-in, permissions, SignalR, background work |
| Contracts | `src/ResolveIT.Application` | Request and response types, role names |
| Data | `src/ResolveIT.Infrastructure` | EF Core, migrations, redaction, client of the AI service |
| Entities | `src/ResolveIT.Domain` | Entities and enums, without dependencies |
| AI service | `ai-service` | Text extraction, embeddings, search, writing and checking answers |

## Who decides what

- **SQL Server is the source of truth** for records, permissions and the text of sources.
- **Qdrant can be rebuilt.** It holds vectors, titles and access details. The API compares it with SQL Server at startup and every 10 minutes.
- **The API decides about access** and redacts text. The AI service trusts the API and has no users of its own.
- **Only the AI service calls the language model.** Browsers cannot reach it.

## Background work in the API

- `KnowledgeProcessingWorker` extracts and indexes documents, incidents and problems. It retries when the AI service is unavailable.
- `SlaMonitorService` records SLA warnings and breaches and notifies people.

Both expect to be the only running copy, so run one instance of the API.

## When something fails

| Unavailable | Effect |
|---|---|
| The language model, Qdrant or the AI service | AI features show a message. Uploads wait. Everything else works. |
| SQL Server | The API returns errors, and `/health/ready` answers 503. |

More: [RAG workflow](RAG.md), [database](DATABASE.md), [security](SECURITY.md).
