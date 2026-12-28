# Docker guide

Docker Compose starts five containers: `client`, `api`, `sqlserver`, `ai-service` and `qdrant`. Give Docker at least 4 GB of memory; 8 GB is better.

## Start

1. Copy `.env.example` to `.env` and replace every `replace-me`. The SQL Server password needs 8 or more characters with upper and lower case, numbers and symbols, but no semicolon. The admin password needs at least 12.
2. Run `docker compose up -d --build`. The first start takes several minutes.
3. Open `http://localhost:5173` and sign in as `admin@resolveit.local`.

`docker compose ps` shows all five containers as healthy. `docker compose down` stops them and keeps the data. `docker compose down -v` **deletes all data**.

## Settings in `.env`

| Variable | Needed | Meaning |
|---|---|---|
| `MSSQL_SA_PASSWORD` | Yes | Database password. Used when the data volume is created. [Changing it later](SECRET_ROTATION.md) needs an extra step. |
| `RESOLVEIT_JWT_KEY` | Yes | Signs sessions. At least 32 characters. |
| `RESOLVEIT_ADMIN_PASSWORD` | Yes | Password of the first administrator, used once |
| `SEED_MANAGER_PASSWORD`, `SEED_ENGINEER_PASSWORD`, `SEED_REQUESTER_PASSWORD` | No | Create the test accounts `manager@`, `engineer@` and `requester@resolveit.local`. Not for production. |
| `AI_SERVICE_API_KEY` | Yes | Shared by the API and the AI service. At least 32 characters. |
| `QDRANT_API_KEY` | Yes | Key for Qdrant |
| `LLM_API_KEY` | For AI answers | A [Groq](https://console.groq.com) key. Without it, search works but no answers are written. |
| `LLM_PROVIDER`, `EMBEDDING_PROVIDER` | No | `openai` uses OpenAI for answers or for search. Defaults: `groq` and `local`. |
| `OPENAI_API_KEY` | With `openai` | A value in your terminal takes priority. |
| `AI_SERVICE_ENABLED` | No | `false` turns AI off |
| `LLM_MODEL`, `EMBEDDING_MODEL`, `EMBEDDING_DIMENSIONS` | No | Other models of the chosen provider. A new embedding model embeds everything again. The image contains only the default local model. |
| `SIMILAR_INCIDENTS_MINIMUM` | No | Lowest similarity shown by "Find Similar", 0 to 1. Default 0.7, for the local model. |
| `MSSQL_PID` | Production | SQL Server edition. The default `Developer` is not licensed for production. |
| `CLIENT_URL` | Production | Address of the website, used in emails |
| `EMAIL_FROM`, `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD` | Production | Email for invitations and password resets |
| `CLIENT_PORT`, `API_PORT`, `SQL_PORT`, `AI_SERVICE_PORT`, `QDRANT_HTTP_PORT` | No | Change these if a port is in use, for example by a local SQL Server on 1433 |

Other API settings, such as `Redaction__RedactIpAddresses`, can be added under `environment` of the `api` service. Two underscores stand for a colon.

## Email

"Forgot password?" and invitations need email. Without it, the page tells users to ask an administrator. Apply changes with `docker compose up -d`.

**Test inbox.** Shows every email at `http://localhost:8025` and delivers none. Anyone who can open that page can use the reset links, so do not use it in production.

```
COMPOSE_PROFILES=test-mail
EMAIL_FROM=resolveit@resolveit.local
SMTP_HOST=mailpit
SMTP_PORT=1025
SMTP_SSL=false
```

**Real email, for example Gmail.** Turn on 2-Step Verification, create an [app password](https://myaccount.google.com/apppasswords), and replace the lines above with:

```
EMAIL_FROM=you@gmail.com
SMTP_HOST=smtp.gmail.com
SMTP_PORT=587
SMTP_USERNAME=you@gmail.com
SMTP_PASSWORD=<the app password, without spaces>
```

Users need a real email address in their account. If an email does not arrive, look for "Password reset email" in `docker compose logs api`.

## Signing in fails

- **Docker has its own database.** Accounts and passwords from a SQL Server on your computer do not exist there. A new one has only `admin@resolveit.local`, with `RESOLVEIT_ADMIN_PASSWORD` from `.env`.
- **Five wrong passwords lock the account for 15 minutes.** The right password fails too during that time, with the same message.
- **Changing a password in `.env` does not change an existing account.** Change it on the Profile page.
- **Lost admin password:** put a new one in `RESOLVEIT_ADMIN_PASSWORD` and run `docker compose run --rm --no-deps api --reset-admin-password`. This also unlocks the account and is recorded in the audit history.
- **Test accounts:** set their passwords in `.env` and run `docker compose up -d api`. Existing accounts are not changed.
- **Other users:** an administrator creates them on the Create User page. Choose a temporary password if email is not set up.

## Data

| Volume | Content | Back up |
|---|---|---|
| `resolveit-sql-data` | Database | Yes |
| `knowledge-documents` | Uploaded documents | Yes, together with the database |
| `api-keys` | Keys for password links | Optional. Without them, open links stop working. |
| `qdrant-data` | Vectors | No. They are created again, which costs money only with OpenAI. |

## Health and logs

- `/health/live`: the API runs. `/health/ready`: it also reaches the database. Both are public and return one word.
- Administrators see the AI service, Qdrant and model settings at `GET /api/ai/status`.
- `docker compose logs -f api` shows the log. Each container keeps at most 50 MB.
- The ports are open only on this computer. See [DEPLOYMENT.md](DEPLOYMENT.md) for access by others.
