# Secret rotation

The first commit (`c61fdbd`, pushed to GitHub) contains credentials. Removing them from the current files does not remove them from Git history, so treat them all as public.

| Credential | Was committed in | How to rotate |
| --- | --- | --- |
| SQL Server `sa` password | `.env.example` | See below |
| JWT signing key | `.env.example` | Set a new `RESOLVEIT_JWT_KEY` in `.env` and restart the API. Everyone must sign in again. |
| Compose admin password | `.env.example` | Change it in the app, then update `RESOLVEIT_ADMIN_PASSWORD` in `.env` |
| Four development account passwords | `README.md`, `appsettings.Development.json`, tracked build output | Sign in as each user and change the password from the profile page |

If any of these values is used anywhere else, change it there too.

## SQL Server password

SQL Server reads `MSSQL_SA_PASSWORD` only when the data volume is first created, so changing `.env` alone breaks the API's connection.

1. With the old password still in `.env`, run `docker compose up -d sqlserver`.
2. Connect as `sa` and run `ALTER LOGIN sa WITH PASSWORD = '<new password>';`.
3. Put the new password in `.env` and run `docker compose up -d`.

## Existing accounts

Changing a seed password in configuration does not change an existing account. Seeding only creates missing accounts.

## Git history

Rotate first: that is what makes the leaked values useless. Rewriting history with `git filter-repo` is optional afterwards. It needs a force-push and a fresh clone for every contributor, and copies may remain in forks and caches.
