# Deployment guide

This describes one server with Docker Compose. Read [LIMITATIONS.md](LIMITATIONS.md) first. The system has not been tested under load or by an outside security tester.

## Install

1. Install Docker and copy the repository to the server.
2. Create `.env` with new random values. See [DOCKER.md](DOCKER.md) for all settings. For production, also set `MSSQL_PID`, `CLIENT_URL` and email.
3. Run `docker compose up -d --build` and wait until `docker compose ps` shows all containers as healthy.
4. Put a web server with HTTPS in front of `127.0.0.1:5173`. **HTTPS is required:** browsers do not keep the session over plain HTTP, except on `localhost`. With [Caddy](https://caddyserver.com), which gets certificates by itself, this is the whole configuration:

   ```
   resolveit.example.com {
       reverse_proxy 127.0.0.1:5173
   }
   ```

   Another server must allow uploads of 21 MB, answers that take 5 minutes, and WebSockets.
5. Sign in, change the admin password, and create the teams and users.

Open only ports 80 and 443 in the firewall.

## Check

- `https://resolveit.example.com/health/ready` shows `Healthy`.
- `GET /api/ai/status` as administrator shows that the AI service, and Qdrant are ready.
- Upload and approve a test document. Ask about it as an employee.
- The AI Monitoring page shows no failed calls.

## Migrations

The API applies missing migrations when it starts. To review the SQL first:

```powershell
dotnet ef migrations script --idempotent --project src/ResolveIT.Infrastructure --startup-project src/ResolveIT.Api -o migrations.sql
```

## Back up

Do both at the same time, and copy the results to another computer:

```powershell
"BACKUP DATABASE [RsolveIT_DB_2] TO DISK='/var/opt/mssql/data/resolveit.bak' WITH INIT, CHECKSUM`nGO" |
  docker compose exec -T sqlserver bash -c 'SQLCMDPASSWORD=$MSSQL_SA_PASSWORD /opt/mssql-tools18/bin/sqlcmd -C -b -S localhost -U sa'
docker compose cp sqlserver:/var/opt/mssql/data/resolveit.bak ./resolveit.bak
docker compose cp api:/data/documents ./documents-backup
```

The files contain confidential data. Practise a restore before you depend on them: stop `api`, restore the database with `RESTORE DATABASE ... WITH REPLACE`, copy the documents back, and start `api`. The search index repairs itself.

## Update

1. Back up.
2. Get the new version and run `docker compose up -d --build`.
3. Check as above.

To go back, use the old version **and** restore the backup. The old version may not work with the new database.

## Watch

- `/health/ready`, free disk space, and lines with `[ERR]` in the API log
- AI Monitoring: failed calls, indexing failures, tokens
- Audit history: denied requests. One request is easy to follow with its correlation ID, which is also in the logs.
- `AuditLogs` and `AIRequestMetrics` grow without limit. Decide how long to keep them.

## Before production use

- [ ] All values in `.env` are new. Values that were once in Git are replaced ([SECRET_ROTATION.md](SECRET_ROTATION.md)).
- [ ] SQL Server has a licensed edition, and the API uses its own login instead of `sa`.
- [ ] HTTPS works and only ports 80 and 443 are open.
- [ ] Email works.
- [ ] A backup was restored successfully.
- [ ] The company agrees that redacted tickets and complete documents are sent to Groq, or to OpenAI if that is configured.
- [ ] The live AI tests pass and [answer quality](RAG_EVALUATION.md) was measured with your own documents.
- [ ] A load test and an independent security test were done.
- [ ] The database has no demo incidents.
