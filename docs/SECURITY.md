# Security and permissions

## Roles

Interface names are in brackets. An older role `Administrator` is changed to `Admin` when the API starts.

| | Admin | IncidentManager (Manager) | SupportEngineer (Support Engineer) | Requester (Employee) |
|---|---|---|---|---|
| Incidents | All | Teams they lead, and incidents without team and engineer | Own teams, and assigned to them | Own tickets, without work notes and root cause |
| Work notes | Yes | Yes, in their scope | Yes, in their scope | No |
| Assign, change priority | Yes | Yes, in their scope | Claim only | No |
| Problems | All | All | No. Approved and shared ones in AI answers | No |
| Changes | Decide | Create and edit | No | No |
| Users, teams, categories, SLA policies | Manage | View | View own teams and SLA policies | SLA policies |
| Knowledge documents | Manage | Approved | Approved | Approved, for all employees or their department |
| AI Assistant | Yes | Yes | Yes | Approved documents only |
| Similar incidents, investigation, AI Intelligence | All | Their scope | Own teams | No |
| Audit history, AI Monitoring | Yes | No | No | No |

AI features use past incidents only if they belong to the engineer's own team, even if another team's incident is assigned to the engineer.

## How access is enforced

- **Every endpoint needs a sign-in** unless it is marked as public. Public ones are sign-in, password setup and reset, registration (which always refuses), and `/health`. Roles are checked at the endpoint, records in `IncidentAccessService`, `KnowledgeAccessService` and `AiAuthorizationService`.
- **Hiding a menu item is not protection.** The browser's role or team is never trusted.
- **SQL Server decides** about each search result, although Qdrant is filtered too. Qdrant contains no document text.
- **Stored answers and reports** are checked again each time they are opened.
- **The language model has no tools.** It returns text and cannot change anything. Text from documents and tickets is marked as data in every request, and statements without a word-for-word quote are removed.

## Sign-in and network

- The session is a signed token in an HttpOnly cookie. Outside Development it is sent over HTTPS only. Signing out, changing the password or role, or deactivating the user ends all sessions of that user.
- Requests that change something need the header `X-Requested-With`, which other websites cannot send.
- Five wrong passwords lock an account for 15 minutes.
- The AI service accepts only requests with its shared key. In Docker Compose, all ports are bound to this computer.

## Feedback, monitoring and audit

- **Feedback:** users rate each answer or investigation as helpful, not helpful, incorrect answer, missing information or incorrect citation, with an optional comment. Each user has one rating per response. Comments are redacted, and administrators can read them without the author's name.
- **AI Monitoring** (`/admin/ai-monitoring`, administrators only): questions, tokens, response times of the embedding model, the vector database and the language model, failed calls, indexing failures and feedback. The table `AIRequestMetrics` has one row for each call to the AI service. It holds no text and no user.
- **Audit history:** every request of a signed-in user to an AI feature is recorded with the user, feature, record IDs, access result (Allowed, Denied, Not available), kinds of data that were redacted, time and correlation ID. The entry is saved before the response is sent. If that fails, the response fails too. Questions, answers and removed values are never recorded.
- **Correlation ID:** returned in the `X-Correlation-ID` header. The same ID is in the logs of both services, the audit history and the metrics.
- **Not deleted automatically:** the audit history and `AIRequestMetrics` keep growing. Decide how long your company keeps them.

See [docs/AI_SECURITY_REVIEW.md](AI_SECURITY_REVIEW.md) for what is tested, and [docs/RAG_EVALUATION.md](RAG_EVALUATION.md) for measuring answer quality.


Test results and open risks are in [AI_SECURITY_REVIEW.md](AI_SECURITY_REVIEW.md) and [LIMITATIONS.md](LIMITATIONS.md). Never commit production secrets. See [docs/SECRET_ROTATION.md](SECRET_ROTATION.md) for credentials that were committed earlier. Use environment variables or a secret manager. JWT signing keys are required from User Secrets or a production secret store. The API stores its short-lived JWT in an HttpOnly cookie, and passwords are hashed by ASP.NET Core Identity. Roles are enforced on backend actions, not only in React.
