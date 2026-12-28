# AI security review

Reviewed on 2026-12-26. The tests run with `dotnet test`. Most are in `tests/ResolveIT.IntegrationTests/AiSecurityTests.cs` and `AiAnswerTests.cs`. Their fake vector index ignores all permissions and returns everything, so they prove that SQL Server decides.

## Access

| Attempt | Result |
|---|---|
| Engineer opens another team's incident, similar incidents or investigation | 403 |
| Engineer asks for work notes of another team | Never part of the evidence |
| Employee opens a draft, pending, rejected or archived document, or one for staff or another department | 404, and never part of an answer or search |
| Employee opens an investigation, even about their own ticket | 403 |
| Employee asks about past incidents | Only approved documents are searched |
| Anyone opens another user's conversation, administrators included | 404 |
| Employee or engineer opens the problem list | 403. Engineers get approved problems that are shared with all staff, in answers only. |
| Request without sign-in to any AI endpoint | 401. A test goes through all endpoints, so a new one without protection fails the build. |

## Work notes

A test puts passwords, an API key, a token, a connection string and personal data into work notes, uses every AI feature, and searches for them in everything that was sent, answered and recorded. None was found. The same check is part of the [end-to-end test](TESTING.md#whole-system), which also reads the log files.

- A note that cannot be redacted safely is left out, and the user is told how many were.
- Work notes are used only for staff, only when `Redaction:WorkNoteFeatures` allows it, and in the assistant only on request.
- The audit entry for a note is saved before the text is sent.

## Found and fixed

- **Search text was not redacted.** What a user typed into `POST /api/knowledge/search` went to OpenAI as it was. It is now redacted, and refused when that is not possible.
- **Denied requests left no trace.** They are now in the audit history.
- **The list of overdue tickets returned complete records.** `GET /api/sla/breaches` always failed because of this. Without that error, employees would have seen the root cause of their tickets. It now returns only public fields.
- **A slow server could make the search for similar incidents fail.** A time limit was removed.
- **The database port was open to the network** in Docker Compose. All ports are now local, and the API no longer runs as root.

## Remaining risks

- **Redaction is not complete.** Patterns cannot recognize a password that looks like normal text, or names of people without an account.
- **Uploaded documents are not redacted.** The sections that match a question are sent to the language model. The person who approves a document must check it for secrets.
- **An engineer who is assigned an incident of another team can open it,** with its work notes. This is the existing rule of the application. AI answers do not use such incidents.
- **Managers see all problem records.** Problems have no team. This is also an existing rule.
- **The language model was not tested live.** Whether it resists instructions hidden in documents was tested only with prepared model output. Run the live tests when OpenAI has credit.
- **Leaked credentials** in the git history must be replaced. See [SECRET_ROTATION.md](SECRET_ROTATION.md).
