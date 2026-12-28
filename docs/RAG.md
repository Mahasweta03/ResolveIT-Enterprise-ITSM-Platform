# RAG workflow and AI features

```mermaid
flowchart LR
    U[Upload] --> X[Extract text] --> C[Split into chunks] --> DB[(SQL Server)]
    C --> E[Embedding model] --> Q[(Qdrant)]
    A[Question] --> R[Redact] --> K[Complete question] --> F[Search Qdrant within the user's scope]
    Q --> F --> V[SQL Server checks access and supplies the text] --> G[Rate sources] --> W[Write answer] --> P[Check quotes] --> O[Answer with citations]
    DB --> V
```

Quality is measured with [RAG_EVALUATION.md](RAG_EVALUATION.md).

## Knowledge base

Admins upload PDF, DOCX and TXT files (up to 20 MB) on the Knowledge Base page. The AI service extracts the text and splits it into chunks, which are stored in SQL Server. While the AI service is off, uploads wait in a queue.

Documents move through Draft, Pending approval, Approved, Rejected and Archived. Only admins see documents that are not approved. An approved document is visible to all employees, IT staff only, or one department, depending on its access level.

Files are stored under generated names in `%LOCALAPPDATA%\ResolveIT\documents`, or in the `knowledge-documents` volume with Docker Compose. Back it up together with the database. Run only one instance of the API, because documents are processed by a single background worker.

### Search index

After extraction, each text section is embedded and stored in Qdrant, whatever its approval status. With the default local model the text stays on the server. With `EMBEDDING_PROVIDER=openai`, the text of every uploaded document goes to OpenAI. Qdrant holds the vectors, titles and access details, but not the text.

- **Access:** Qdrant only narrows a search. SQL Server decides again which results the user may read, and supplies the text.
- **Delay:** an approved document can be found after a few seconds, when the index is updated. A document that is archived, or whose access changes, disappears from results at once.
- **Outages:** documents wait and are retried every 30 seconds. After three timeouts or bad responses, a document is marked as failed; use Reprocess to try again.
- **Repair:** at startup and every 10 minutes, the API compares Qdrant with SQL Server. It removes vectors of deleted documents and re-creates missing ones, so Qdrant needs no backup.
- **Changing the model:** set `EMBEDDING_PROVIDER`, `EMBEDDING_MODEL` and `EMBEDDING_DIMENSIONS` on the AI service. All documents are then embedded again in a new collection, and search is incomplete until that finishes.
- **Sharing a Qdrant server:** give each database its own `QDRANT_COLLECTION_PREFIX`. Otherwise each API deletes the other's vectors.

## AI answers

`POST /api/ai/ask` with `{ "question": "...", "includeWorkNotes": false }` answers a question from company knowledge. The [AI Assistant](#ai-assistant) page uses the same steps.

1. The language model completes the question and adds search words.
1. The API works out what the user may use from the signed-in identity and SQL Server. Roles or teams sent by the browser are ignored.
2. The AI service searches Qdrant by meaning and by exact words, limited to that scope.
3. The API checks every result in SQL Server again and loads the text from there.
4. The language model rates the sources and answers from the useful ones only (at most 6 sources and 12,000 characters).
5. Every statement must quote a source word for word, and a separate check must confirm that the quote supports it. Other statements are removed. If nothing useful remains, there is no answer.

| Role | Can be used in answers |
|---|---|
| Employee | Approved documents for all employees or their department |
| Support engineer | Also approved staff documents, finished incidents of their own teams, and approved problems shared with all staff |
| Incident manager | Also approved staff documents, finished incidents of the teams they lead or that nobody owns, and approved problems |
| Admin | All approved documents, finished incidents and approved problems |

- **Finished incidents** are resolved or closed and have a resolution. **Problems** must be a known error, resolved or closed, and approved on the Problems page. Changing their content removes the approval.
- **Work notes** are used only when a staff member sets `includeWorkNotes` and `Redaction:WorkNoteFeatures` contains `Ask`. They are never stored in Qdrant. Each use is written to the audit history.
- **Redaction:** see [REDACTION.md](REDACTION.md).
- **Privacy:** the redacted text of finished incidents and approved problems is indexed, and with `EMBEDDING_PROVIDER=openai` sent to OpenAI for that. Set `KnowledgeBase:IndexTickets` to `false` to turn this off and remove them from Qdrant.
- **Confidence** (High, Medium, Low, None) follows fixed rules about the evidence. It is not a probability.
- **Limit:** 20 questions or searches per user each minute.
- **Model:** set `LLM_MODEL` on the AI service. The default is `gpt-6-luna`.

## AI Assistant

Every user has an **AI Assistant** page (`/assistant`) with saved conversations. Employees get answers from approved documents they may read. Staff can also get the sources in the table above, and can tick **Use redacted work notes** for one question.

- **Private:** only the owner can open a conversation. Administrators cannot. A conversation held as staff is closed to a user who becomes an employee.
- **Follow-up questions** are understood from the last five questions of the user. Earlier answers are never sent to the model, so they cannot become evidence. The assistant therefore does not understand "explain step 2"; name the topic instead.
- **Checked every time:** each answer is stored with all sources it was written from. If the user may no longer read one of them, the answer, its question and a title made from that question are hidden. They come back when access returns.
- **Stored:** questions are saved after redaction. Nothing is saved when an answer fails. Users can delete their own conversations, which removes them for good and leaves an audit entry without the text.
- **Limits:** 20 questions per user each minute, shared with `POST /api/ai/ask`, and 100 questions per conversation. Each question needs up to four model calls.

## Similar incidents

Staff can press **Find Similar** on an incident. `GET /api/incidents/{id}/similar` returns up to five finished incidents with their root cause, resolution and relevance score.

- **Access:** support engineers get incidents of their own teams only. The limit is part of the search, and SQL Server checks it again. An incident of another team is not returned even when it is assigned to the engineer.
- **Relevance score** compares the meaning of the texts. It does not say that the cause is the same. Weaker matches than `SimilarIncidents:MinimumSimilarity` (0.7 in Docker, otherwise 0.3) are left out. The right value depends on the embedding model.
- **Upkeep:** changed incidents are indexed again within seconds. Reopened or deleted incidents, and problems without approval, are removed. Administrators see failures at `GET /api/ai/index` and retry them with `POST /api/ai/index/retry`.

## AI investigation

Staff can press **Investigate with AI** on an incident they may open. `POST /api/incidents/{id}/investigations` writes a report with possible causes, steps, similar incidents, sources and a rating of the evidence.

1. The API redacts the incident and its work notes. Notes are used only if `Redaction:WorkNoteFeatures` contains `Investigation`.
2. It searches documents, approved problems and past incidents with the user's own rights. Support engineers get past incidents of their own teams only.
3. The AI service rates the sources, drafts the report, and removes every statement without a word-for-word quote or without support in that quote.
4. The report, its citations and all sources given to the model are stored.

- **It cannot change anything.** The model has no tools and returns only text. The API only adds the report. Steps that would change a system are marked and need a person's approval. The mark is a help, not a guarantee.
- **Who can read a report:** staff who may open the incident and may read every source given to the model. A report by an administrator can therefore be hidden from an engineer. A report is also hidden when one of its sources is reopened, archived or no longer shared.
- **Evidence and confidence** follow fixed rules and are not probabilities. Lists marked "AI suggestion, no source" are not checked.
- **Limit:** 5 investigations per user each minute. Each one needs up to three model calls.

## AI Intelligence dashboard

Staff have an **AI Intelligence** page (`/intelligence`) about recurring problems. It is separate from the existing dashboards, which have not changed.

- **Scope:** every number comes only from incidents the user may use. Support engineers get their own teams, managers the teams they lead and incidents nobody owns, administrators everything. Other teams are not in any total, comparison or list. Employees have no access; their own tickets are on their dashboard.
- **Numbers:** SQL Server counts incidents and calculates distributions and average resolution times. They cover incidents created in the chosen weeks.
- **Recurring patterns:** incidents in one category whose titles and error messages share at least half of their words. Root causes, errors and troubleshooting steps need 60%. This is a fixed rule without AI. It can miss the same problem in different words. It reads the newest 1,000 incidents of the period.
- **Proven resolutions** come from finished incidents that were never reopened.
- **AI summary:** written only when someone presses the button, and not stored. The model gets the calculated numbers as sentences, solved incidents, approved problems and documents. Every statement needs a word-for-word quote, a statement with a number that is not in its quotes is removed, and a second check must confirm the rest. Preventive measures need a source that describes them.
- **Limit:** 5 summaries or investigations per user each minute. A summary needs two model calls and up to three searches.
