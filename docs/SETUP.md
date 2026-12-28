# Local setup

You need the .NET 8 SDK, Node.js 20 or newer, and SQL Server. The AI features also need [Docker](DOCKER.md) and a free [Groq](https://console.groq.com) key. Everything else works without them.

## Run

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


Configure the signing key and initial administrator in User Secrets before starting the API. Use a unique password that meets the Identity policy (12+ characters with upper/lowercase, a number, and a symbol):

The Development profile lists the seed accounts below without passwords. An account is created only when you set its password in User Secrets. Production does not use these Development settings.

The Development connection string in `appsettings.Development.json` names one developer's SQL Server. Override it as shown below. The API applies the migrations when it starts.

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

The configured seed account is created only when its email does not already exist. Existing Identity users and incident records remain in the same database. Accounts invited by an administrator cannot sign in until the person sets a password with the emailed link, which works once and for two hours. If it expires, use **Resend invitation** in User Management. In Development, the link is returned in the UI when SMTP is not configured. To send invitations and recovery emails, set `Email:From`, `Email:Smtp:Host`, `Email:Smtp:Port`, and optional `Email:Smtp:Username`, `Email:Smtp:Password`, and `Email:Smtp:EnableSsl` values in User Secrets or environment variables. Set `Client:BaseUrl` to the frontend's public URL when deploying.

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


## AI service

`ai-service/` is an internal FastAPI service, with Qdrant as its vector database. Browsers never call it. To use the one from Docker Compose with an API that runs outside Docker, fill in `.env` (see [DOCKER.md](DOCKER.md)) and run:

```powershell
docker compose up -d --build ai-service
dotnet user-secrets set "AiService:Enabled" "true" --project src/ResolveIT.Api/ResolveIT.Api.csproj
dotnet user-secrets set "AiService:ApiKey" "<AI_SERVICE_API_KEY from .env>" --project src/ResolveIT.Api/ResolveIT.Api.csproj
```

Restart the API. Administrators can check the connection at `GET /api/ai/status`.

### Without Docker

Docker Desktop needs a lot of memory. On Windows, the AI service and Qdrant can also run directly. Install them once, in `%LOCALAPPDATA%\ResolveIT\ai`:

1. Download `qdrant-x86_64-pc-windows-msvc.zip` from the [Qdrant 1.21.0 release](https://github.com/qdrant/qdrant/releases/tag/v1.21.0) and put `qdrant.exe` in the folder `qdrant-1.21.0`.
2. Create the Python 3.11 environment:

```powershell
py -3.11 -m venv "$env:LOCALAPPDATA\ResolveIT\ai\venv"
& "$env:LOCALAPPDATA\ResolveIT\ai\venv\Scripts\python.exe" -m pip install -r ai-service/requirements.txt
```

Set the same user secrets as above, then start both programs and keep the window open:

```powershell
py -3.11 scripts/start_ai.py
```

Uploaded files are stored in `%LOCALAPPDATA%\ResolveIT\documents`. Set `KnowledgeBase:StoragePath` to use another folder.

## Demo incidents

60 invented incidents, `DEMO-0001` to `DEMO-0060`, can be added to a development database. They have a "Demo data" badge, and dashboards and reports count them.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
./scripts/demo-data.ps1 -Database YOUR_DATABASE_NAME          # Add. Running it again adds nothing.
./scripts/demo-data.ps1 -Database YOUR_DATABASE_NAME -Remove  # Remove
```

The command refuses to run outside the Development environment, when the name does not match the configured database, or when the name contains "prod" or "live". It also applies pending migrations. An administrator must exist.
