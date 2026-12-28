# ResolveIT ERD

```mermaid
erDiagram
    APPLICATIONUSERS ||--o{ INCIDENTS : creates
    APPLICATIONUSERS }o--o| TEAMS : member
    TEAMS ||--o{ INCIDENTS : owns
    INCIDENTS ||--|| INCIDENTSLAS : has
    INCIDENTS ||--o{ INCIDENTCOMMENTS : contains
    INCIDENTS ||--o| INCIDENTHISTORY : audited_by
    PROBLEMRECORDS ||--o{ PROBLEMINCIDENTLINKS : links
    INCIDENTS ||--o{ PROBLEMINCIDENTLINKS : linked_to
    CHANGEREQUESTS ||--o{ CHANGEAPPROVALS : approved_by
    SLAPOLICIES ||--o{ INCIDENTS : applies_by_priority
    APPLICATIONUSERS ||--o{ KNOWLEDGEDOCUMENTS : uploads
    INCIDENTCATEGORIES ||--o{ KNOWLEDGEDOCUMENTS : categorizes
    DEPARTMENTS |o--o{ KNOWLEDGEDOCUMENTS : restricts
    KNOWLEDGEDOCUMENTS ||--o{ DOCUMENTCHUNKS : split_into
    KNOWLEDGEDOCUMENTS ||--o{ AIINDEXINGJOBS : processed_by
```

## Key relationships

- An incident belongs to one creator and optionally one team and engineer.
- Incident SLA is a one-to-one relationship with independent response and resolution deadlines.
- Comments and history are incident-owned records. Each incident has many comments and one history row.
- Problems can link to many incidents; each incident can belong to problem records.
- Change requests can have multiple approval decisions.
- Deleting a knowledge document deletes its chunks and jobs. `DocumentChunks.VectorId` is the ID of the chunk's point in Qdrant.
- `AIIndexedRecords` tracks which incidents and problems are in Qdrant. It has no foreign keys, so that vectors can still be removed after a record is deleted.
- `AIIndexedRecords.Redaction` stores which kinds of data were removed and how many, never the data itself.
- `AIConversations` belongs to one user and is deleted with them. `AIConversationMessages` holds redacted questions and answers. `SourceMetadata` is JSON with the citations and every source an answer was written from.
- `AIInvestigations` stores AI reports about incidents. `AIInvestigationSources` lists every source given to the model, with a number if it was cited.
- `Incidents.IsDemoData` marks invented incidents. They use `DEMO-` numbers and not `TicketSequences`.
- `ProblemRecords.IsApproved` and `Sharing` decide who gets a problem in AI answers.
- Ticket numbers are allocated through `TicketSequences.NextNumber` inside a transaction.
- `AIFeedback` has one rating per user and response. `ResponseId` is an answer in `AIConversationMessages` or a report in `AIInvestigations`, as `ResponseType` says, so it has no foreign key. The rating is deleted with its conversation or user.
- `AIRequestMetrics` has the speed, token counts and failure of each call to the AI service. It has no relations and no text.
- `AuditLogs.Outcome` is the access result of requests to AI features. `AuditLogs.CorrelationId` links the entries of one request.
