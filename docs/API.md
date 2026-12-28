# API

In Development, Swagger at `/swagger` shows all fields. Requests and responses are JSON, except file uploads and downloads. Times are UTC.

- **Sign-in:** `POST /api/auth/login` sets a cookie. Requests that change something also need the header `X-Requested-With: XMLHttpRequest`.
- **Errors:** 400 invalid input, 401 not signed in, 403 not allowed, 404 missing or hidden, 409 not possible in this state, 422 text could not be checked for sensitive data, 429 too many requests, 503 AI service unavailable.
- **Tracing:** AI requests return `X-Correlation-ID`.

**Who:** Public, All (signed in), Staff (Admin, Manager, Engineer), Leaders (Admin, Manager), or one role. All lists and records are also limited to what the user may see, see [SECURITY.md](SECURITY.md).

## Sign-in

| Endpoint | Who | Purpose |
|---|---|---|
| `POST /api/auth/login` | Public | Sign in |
| `POST /api/auth/logout` | All | End all sessions of the user |
| `GET /api/auth/me` | All | Current user |
| `PUT /api/auth/profile` | All | Change own profile |
| `POST /api/auth/change-password` | All | Change own password |
| `POST /api/auth/setup-password` | Public | Set the first password with the link from an invitation |
| `POST /api/auth/forgot-password` | Public | Request a reset link |
| `POST /api/auth/reset-password` | Public | Set a new password with that link |
| `POST /api/auth/register` | Public | Always refuses, because administrators create accounts |

## Incidents

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/incidents` | All | List, with filters and pages |
| `POST /api/incidents` | All | Create |
| `GET /api/incidents/{id}` | All | Details. Employees do not get internal fields. |
| `PUT /api/incidents/{id}` | Leaders, Employee | Edit |
| `PATCH /api/incidents/{id}/assign` | Leaders | Assign to a team or engineer |
| `PATCH /api/incidents/assign-team` | Leaders | Assign several to a team |
| `POST /api/incidents/{id}/claim` | Engineer | Take a ticket of the own team |
| `GET /api/incidents/{id}/assignments` | All | Assignment history |
| `GET /api/incidents/{id}/assignments/current` | All | Current assignment |
| `PATCH /api/incidents/{id}/priority` | Leaders | Change the priority |
| `PATCH /api/incidents/{id}/status` | Staff | Change the status |
| `POST /api/incidents/{id}/resolve` | Staff | Resolve. Engineers need to be assigned. |
| `POST /api/incidents/{id}/confirm-resolution` | Employee | Confirm the solution |
| `POST /api/incidents/{id}/reopen` | All | Reopen |
| `POST /api/incidents/{id}/comments` | All | Comment, or work note with `isInternal` (staff only) |
| `GET /api/incidents/{id}/history` | All | Changes |
| `GET /api/incidents/{id}/attachments` | All | List of files |
| `POST /api/incidents/{id}/attachments` | All | Attach a file |
| `GET /api/incidents/{id}/attachments/{attachmentId}` | All | Download a file |
| `GET /api/incidents/{id}/sla` | All | Deadlines |

## SLA, dashboards and reports

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/sla/policies` | All | Limits for each priority |
| `POST /api/sla/policies` | Admin | Create |
| `PUT /api/sla/policies/{id}` | Admin | Change |
| `GET /api/sla/overview` | All | Totals |
| `GET /api/sla/monitor` | All | Open tickets with their deadlines |
| `GET /api/sla/breaches` | All | Overdue tickets |
| `GET /api/dashboard/summary` | All | Totals |
| `GET /api/dashboard/admin-summary` | Admin | Admin dashboard |
| `GET /api/dashboard/manager-summary` | Manager | Manager dashboard |
| `GET /api/dashboard/engineer-summary` | Engineer | Engineer dashboard |
| `GET /api/dashboard/priority-breakdown` | All | Tickets by priority |
| `GET /api/dashboard/priority-queue` | All | Open tickets by priority |
| `GET /api/dashboard/critical-watchlist` | All | Most urgent tickets |
| `GET /api/dashboard/trends` | All | Tickets per day |
| `GET /api/dashboard/team-performance` | All | Results of teams |
| `GET /api/reports/summary` | All | Report for a period |

## Problems and changes

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/problems` | Leaders | List |
| `POST /api/problems` | Leaders | Create |
| `GET /api/problems/{id}` | Leaders | Details |
| `PUT /api/problems/{id}` | Leaders | Edit. Changed content removes the approval. |
| `PUT /api/problems/{id}/sharing` | Leaders | Approve for AI answers, for managers only or all staff |
| `GET /api/changes` | Leaders | List |
| `POST /api/changes` | Leaders | Create |
| `GET /api/changes/{id}` | Leaders | Details |
| `PUT /api/changes/{id}` | Leaders | Edit |
| `POST /api/changes/{id}/approve` | Admin | Approve |
| `POST /api/changes/{id}/reject` | Admin | Reject |

## Administration

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/users` | Leaders | List |
| `POST /api/users` | Admin | Create, with invitation or temporary password |
| `POST /api/users/{id}/invitation` | Admin | Send a new invitation to someone who has not set a password yet. Earlier links stop working. |
| `GET /api/users/{id}` | Leaders | Details |
| `PUT /api/users/{id}` | Admin | Edit |
| `PATCH /api/users/{id}/status` | Admin | Activate or deactivate |
| `PATCH /api/users/{id}/role` | Admin | Change the role |
| `GET /api/teams` | Staff | List |
| `POST /api/teams` | Admin | Create |
| `GET /api/teams/{id}` | Staff | Details |
| `PUT /api/teams/{id}` | Admin | Edit |
| `GET /api/teams/{id}/members` | Staff | Members |
| `POST /api/teams/{id}/members` | Admin | Add a member |
| `DELETE /api/teams/{id}/members/{userId}` | Admin | Remove a member |
| `GET /api/categories` | All | Incident categories |
| `POST /api/categories` | Admin | Create |
| `PUT /api/categories/{id}` | Admin | Edit |
| `GET /api/job-categories` | All | Job categories |
| `GET /api/job-categories/{id}` | All | Details |
| `POST /api/job-categories` | Admin | Create |
| `PUT /api/job-categories/{id}` | Admin | Edit |
| `GET /api/departments` | All | Departments |
| `POST /api/departments` | Admin | Create |
| `PUT /api/departments/{id}` | Admin | Edit |
| `GET /api/audit-logs` | Admin | Audit history |
| `GET /api/notifications` | All | Own notifications |
| `PATCH /api/notifications/{id}/read` | All | Mark as read |
| `GET /api/engineer/tasks` | Engineer | Own tasks |
| `POST /api/engineer/tasks` | Engineer | Create |
| `PATCH /api/engineer/tasks/{id}/complete` | Engineer | Complete |

## Knowledge base

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/knowledge/documents` | All | List. Only administrators see unapproved documents. |
| `POST /api/knowledge/documents` | Admin | Upload (form data: `title`, `categoryId`, `accessLevel`, `departmentId`, `file`) |
| `GET /api/knowledge/documents/{id}` | Admin | Details and processing |
| `GET /api/knowledge/documents/{id}/chunks` | Admin | Extracted text |
| `GET /api/knowledge/documents/{id}/file` | All | Download |
| `PATCH /api/knowledge/documents/{id}/status` | Admin | Submit, approve, reject or archive |
| `POST /api/knowledge/documents/{id}/reprocess` | Admin | Extract and index again |
| `DELETE /api/knowledge/documents/{id}` | Admin | Delete |
| `POST /api/knowledge/search` | All | Search (`query`, `limit`) |

## AI

| Endpoint | Who | Purpose |
|---|---|---|
| `POST /api/ai/ask` | All | One question (`question`, `includeWorkNotes`) |
| `GET /api/ai/conversations` | All | Own conversations |
| `POST /api/ai/conversations` | All | Start one with a question |
| `GET /api/ai/conversations/{id}` | All | Open. Only the owner can. |
| `POST /api/ai/conversations/{id}/messages` | All | Next question |
| `DELETE /api/ai/conversations/{id}` | All | Delete |
| `PUT /api/ai/conversations/{id}/messages/{messageId}/feedback` | All | Rate (`feedbackType`, `comments`) |
| `GET /api/incidents/{id}/similar` | Staff | Similar finished incidents |
| `POST /api/incidents/{id}/investigations` | Staff | Write a report |
| `GET /api/incidents/{id}/investigations/latest` | Staff | Latest report |
| `PUT /api/incidents/{id}/investigations/{investigationId}/feedback` | Staff | Rate it |
| `GET /api/ai/intelligence` | Staff | Numbers and patterns (`weeks`) |
| `POST /api/ai/intelligence/summary` | Staff | AI summary of them |
| `GET /api/ai/status` | Admin | Connection of the AI service |
| `GET /api/ai/index` | Admin | State of the search index |
| `POST /api/ai/index/retry` | Admin | Try failed records again |
| `GET /api/ai/monitoring` | Admin | Use, speed, failures and feedback (`days`) |

## Other

- `GET /health/live` and `GET /health/ready` are public, see [DOCKER.md](DOCKER.md#health-and-logs).
- `/hubs/notifications` is a SignalR hub. The website does not use it yet.
- The AI service has its own API under `/api/v1`. Only the ASP.NET Core API calls it, with the header `X-API-Key`.
