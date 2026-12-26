# ResolveIT

ResolveIT is a production-style IT Incident and SLA Management platform built with ASP.NET Core 8, Entity Framework Core, SQL Server/Identity, SignalR, React, TypeScript, and Vite.

## Demo

- API: `http://localhost:5156`
- Swagger: `http://localhost:5156/swagger`
- UI: `http://localhost:5173`
- Local admin credentials are supplied through .NET User Secrets; see the setup below.

## Architecture

The solution follows Clean Architecture:

- `ResolveIT.Domain`: entities and enums
- `ResolveIT.Application`: DTO contracts
- `ResolveIT.Infrastructure`: EF Core database context
- `ResolveIT.Api`: REST API, Identity, JWT, controllers, and SignalR
- `resolveit-client`: React/TypeScript UI

Dependencies point inward; Domain has no dependency on infrastructure or API code.

## Run locally

Backend:

```powershell
dotnet restore
dotnet build ResolveIT.sln
dotnet run --project src/ResolveIT.Api/ResolveIT.Api.csproj
```

Frontend:

```powershell
cd resolveit-client
npm install
npm run dev
```

Development is configured to use the SQL Server instance `MAHASWETASAHA` with Windows authentication and the `ResolveIT_DB` database. On startup, the API applies the existing EF Core migrations. The Windows account running the API needs permission to connect to SQL Server and create or update schema objects.

Configure the signing key and initial administrator in User Secrets before starting the API. Use a unique password that meets the Identity policy (12+ characters with upper/lowercase, a number, and a symbol):

The Development profile lists the seed accounts below without passwords. An account is created only when you set its password in User Secrets. Production does not use these Development settings.

The Development SQL Server connection and Docker Compose API are configured for `RsolveIT_DB_2`. EF Core applies the existing migrations to that database on API startup. The Compose SQL Server data is stored in the `resolveit-sql-data` volume so it survives container recreation.

| Role | Email |
| --- | --- |
| Admin | `admin@resolveit.local` |
| Incident Manager | `manager@resolveit.local` |
| Support Engineer | `engineer@resolveit.local` |
| Requester | `requester@resolveit.local` |

```powershell
dotnet user-secrets init --project src/ResolveIT.Api/ResolveIT.Api.csproj
dotnet user-secrets set "Jwt:Key" "<random-secret-at-least-32-bytes>" --project src/ResolveIT.Api/ResolveIT.Api.csproj
dotnet user-secrets set "SeedAdmin:Email" "admin@resolveit.local" --project src/ResolveIT.Api/ResolveIT.Api.csproj
dotnet user-secrets set "SeedAdmin:Password" "<your-strong-admin-password>" --project src/ResolveIT.Api/ResolveIT.Api.csproj
dotnet user-secrets set "SeedUsers:0:Password" "<manager-password>" --project src/ResolveIT.Api/ResolveIT.Api.csproj
dotnet user-secrets set "SeedUsers:1:Password" "<engineer-password>" --project src/ResolveIT.Api/ResolveIT.Api.csproj
dotnet user-secrets set "SeedUsers:2:Password" "<requester-password>" --project src/ResolveIT.Api/ResolveIT.Api.csproj
```

The configured seed account is created only when its email does not already exist. Existing Identity users and incident records remain in the same database. Admin-created accounts start inactive and receive a two-hour password setup link. In Development, the link is returned in the UI when SMTP is not configured. To send invitations and recovery emails, set `Email:From`, `Email:Smtp:Host`, `Email:Smtp:Port`, and optional `Email:Smtp:Username`, `Email:Smtp:Password`, and `Email:Smtp:EnableSsl` values in User Secrets or environment variables. Set `Client:BaseUrl` to the frontend's public URL when deploying.

Run the API on the port used by the frontend:

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/ResolveIT.Api/ResolveIT.Api.csproj --no-launch-profile --urls http://localhost:5156
```

If your SQL Server address or authentication differs, override the connection string for that PowerShell session. For Windows authentication:

```powershell
$env:ConnectionStrings__ResolveIt = "Server=YOUR_SERVER_OR_INSTANCE;Database=ResolveIT_DB;Integrated Security=True;TrustServerCertificate=True;Encrypt=False"
```

With SQL authentication, provide the connection string through a local environment variable or a secret store; do not commit credentials to `appsettings.json`.

## SQL Server and migrations

The API applies migrations automatically at startup. To apply them manually, run:

```powershell
dotnet ef database update --project src/ResolveIT.Infrastructure --startup-project src/ResolveIT.Api
```

The Docker Compose setup creates `RsolveIT_DB_2` on SQL Server 2022. Copy `.env.example` to `.env`, replace the sample values, then start Compose. SQL data is stored in the named `resolveit-sql-data` volume.

## Docker

```powershell
docker compose up --build
```

Stop containers:

```powershell
docker compose down
```

## Tests

```powershell
dotnet test ResolveIT.sln
```

## AI service

`ai-service/` is an internal FastAPI service, with Qdrant as its vector database. Browsers never call it: the ASP.NET Core API does, using a shared key. It has no AI features yet. Admins can check the connection at `GET /api/ai/status`.

Docker Compose starts both services. Add `AI_SERVICE_API_KEY` and `QDRANT_API_KEY` to `.env` first.

To use the Compose AI service from an API running outside Docker:

```powershell
docker compose up -d --build ai-service
dotnet user-secrets set "AiService:Enabled" "true" --project src/ResolveIT.Api/ResolveIT.Api.csproj
dotnet user-secrets set "AiService:ApiKey" "<AI_SERVICE_API_KEY from .env>" --project src/ResolveIT.Api/ResolveIT.Api.csproj
```

Run its tests with Python 3.11:

```powershell
cd ai-service
py -3.11 -m venv .venv
.venv\Scripts\python -m pip install -r requirements-dev.txt
.venv\Scripts\python -m pytest
```

## Main APIs

- `POST /api/auth/login`
- `GET /api/incidents`
- `POST /api/incidents`
- `PATCH /api/incidents/{id}/status`
- `POST /api/incidents/{id}/comments`
- `GET /api/dashboard/summary`
- `GET /api/sla/policies`
- `GET /api/problems`
- `GET /api/changes`

## Security

Never commit production secrets. See [docs/SECRET_ROTATION.md](docs/SECRET_ROTATION.md) for credentials that were committed earlier. Use environment variables or a secret manager. JWT signing keys are required from User Secrets or a production secret store. The API stores its short-lived JWT in an HttpOnly cookie, and passwords are hashed by ASP.NET Core Identity. Roles are enforced on backend actions, not only in React.
