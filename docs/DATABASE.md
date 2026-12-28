# Database

SQL Server, managed with EF Core. Relations are drawn in [ERD.md](ERD.md). The columns below come from a database that was created by all migrations. `?` means that a column may be empty.

## Users and organization

| Table | Content | Columns | Foreign keys |
|---|---|---|---|
| `AspNetUsers` | Accounts. Password hashes, never passwords | Id, DisplayName, IsActive, TeamId?, UserName?, NormalizedUserName?, Email?, NormalizedEmail?, EmailConfirmed, PasswordHash?, SecurityStamp?, ConcurrencyStamp?, PhoneNumber?, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnd?, LockoutEnabled, AccessFailedCount, CreatedAtUtc, UpdatedAtUtc, Department?, EmployeeId (unique, assigned automatically), JobTitle?, MustChangePassword, DepartmentId? | TeamId to Teams, DepartmentId to Departments |
| `AspNetRoles` | Four roles | Id, Name?, NormalizedName?, ConcurrencyStamp? | None |
| `AspNetUserRoles` | Role of each user | UserId, RoleId | UserId to AspNetUsers, RoleId to AspNetRoles |
| `Teams` | Teams and their lead | TeamId, TeamName, Description?, TeamLeadUserId?, IsActive, CreatedAtUtc, UpdatedAtUtc | TeamLeadUserId to AspNetUsers |
| `TeamMembers` | Extra team memberships | TeamMemberId, TeamId, UserId, JoinedAtUtc, CreatedAtUtc, UpdatedAtUtc | TeamId to Teams, UserId to AspNetUsers |
| `Departments` | Departments | Id, Name, IsActive, CreatedAtUtc, UpdatedAtUtc | None |

## Incidents and SLA

| Table | Content | Columns | Foreign keys |
|---|---|---|---|
| `Incidents` | Tickets | Id, TicketNumber, Title, Description, Category, Priority, Status, CreatedByUserId, AssignedToUserId?, TeamId?, ResolvedAtUtc?, ClosedAtUtc?, CreatedAtUtc, UpdatedAtUtc, CategoryId, ResolutionSummary?, Application?, ErrorMessage?, IsDemoData, RootCause?, TroubleshootingSteps? | CreatedByUserId to AspNetUsers, AssignedToUserId to AspNetUsers, TeamId to Teams, CategoryId to IncidentCategories |
| `IncidentCategories` | Categories | CategoryId, CategoryName, Description?, IsActive | None |
| `IncidentAssignments` | Assignment history | AssignmentId, IncidentId, AssignedToUserId?, AssignedByUserId, TeamId?, AssignedAtUtc, IsCurrent, AssignmentInstructions? | IncidentId to Incidents, AssignedToUserId to AspNetUsers, AssignedByUserId to AspNetUsers, TeamId to Teams |
| `IncidentComments` | Comments. `IsInternal` marks work notes | Id, IncidentId, AuthorUserId, Body, IsInternal, CreatedAtUtc, UpdatedAtUtc | IncidentId to Incidents, AuthorUserId to AspNetUsers |
| `IncidentHistory` | One row per incident: current status, latest change, and all changes as JSON in `Steps` | Id, IncidentId (unique), Status, ActorUserId, Action, Details?, OldValue?, NewValue?, Steps?, CreatedAtUtc, UpdatedAtUtc | IncidentId to Incidents, ActorUserId to AspNetUsers |
| `IncidentAttachments` | Attached files | Id, IncidentId, FileName, ContentType, FileSize, UploadedByUserId, Content, CreatedAtUtc, UpdatedAtUtc | IncidentId to Incidents |
| `EngineerTasks` | Tasks of engineers | Id, IncidentId, AssignedToUserId, CreatedByUserId, Title, IsCompleted, DueAtUtc?, CompletedAtUtc?, CreatedAtUtc, UpdatedAtUtc | IncidentId to Incidents |
| `JobCategories` | Job categories | JobCategoryId, CategoryName, Description?, IsActive | None |
| `SlaPolicies` | Limits for each priority | Id, Priority, Name, ResponseMinutes, ResolutionMinutes, IsActive, CreatedAtUtc, UpdatedAtUtc | None |
| `IncidentSlas` | Deadlines and breaches of each ticket | Id, IncidentId, ResponseDeadlineUtc, ResolutionDeadlineUtc, RespondedAtUtc?, ResolvedAtUtc?, ResponseBreached, ResolutionBreached, CreatedAtUtc, UpdatedAtUtc, SlaPolicyId | IncidentId to Incidents, SlaPolicyId to SlaPolicies |
| `EscalationHistories` | Escalations | Id, IncidentId, EventKey, SlaStage, EventType, DeadlineUtc, CreatedAtUtc, UpdatedAtUtc | IncidentId to Incidents |
| `Notifications` | Messages for users | Id, UserId, Title, Message, IsRead, Link?, CreatedAtUtc, UpdatedAtUtc, DeduplicationKey? | UserId to AspNetUsers |
| `TicketSequences` | Next ticket number | Name, NextNumber | None |

## Problems and changes

| Table | Content | Columns | Foreign keys |
|---|---|---|---|
| `ProblemRecords` | Problems. `IsApproved` and `Sharing` control their use in AI answers | Id, Title, Description, RootCause?, Workaround?, PermanentSolution?, Status, OwnerUserId?, CreatedAtUtc, UpdatedAtUtc, ApprovedAtUtc?, ApprovedByUserId?, IsApproved, Sharing | None |
| `ProblemIncidentLinks` | Incidents of a problem | Id, ProblemRecordId, IncidentId, CreatedAtUtc, UpdatedAtUtc | ProblemRecordId to ProblemRecords, IncidentId to Incidents |
| `ChangeRequests` | Changes | Id, Title, Description, BusinessJustification, RiskAssessment, ImpactAssessment, ImplementationPlan, RollbackPlan, PlannedStartUtc?, PlannedEndUtc?, Status, RequestedByUserId, CreatedAtUtc, UpdatedAtUtc | RequestedByUserId to AspNetUsers |
| `ChangeApprovals` | Decisions about changes | Id, ChangeRequestId, ApproverUserId, IsApproved, Comments?, CreatedAtUtc, UpdatedAtUtc | ChangeRequestId to ChangeRequests, ApproverUserId to AspNetUsers |

## Knowledge and AI

| Table | Content | Columns | Foreign keys |
|---|---|---|---|
| `KnowledgeDocuments` | Uploaded documents, approval and access level | Id, Title, FileName, FileType, FileSize, StorageKey, CategoryId, DepartmentId?, UploadedByUserId, AccessLevel, ApprovalStatus, ReviewedByUserId?, ReviewedAtUtc?, ReviewComment?, ProcessingStatus, ProcessingError?, ProcessedAtUtc?, PageCount?, Metadata?, CreatedAtUtc, UpdatedAtUtc, EmbeddingModel?, IndexedApprovalStatus?, IndexedAtUtc?, IndexingAttempts, IndexingError?, IndexingStatus | CategoryId to IncidentCategories, DepartmentId to Departments, UploadedByUserId to AspNetUsers, ReviewedByUserId to AspNetUsers |
| `DocumentChunks` | Text sections. `VectorId` is the point in Qdrant | Id, DocumentId, ChunkIndex, ChunkText, PageNumber?, Metadata?, VectorId? | DocumentId to KnowledgeDocuments |
| `AIIndexingJobs` | Processing of documents | Id, DocumentId, JobStatus, FailedAttempts, StartedAtUtc?, CompletedAtUtc?, ErrorMessage?, CreatedAtUtc, UpdatedAtUtc | DocumentId to KnowledgeDocuments |
| `AIIndexedRecords` | Incidents and problems in Qdrant | SourceId, SourceType, SourceUpdatedAtUtc, VectorCount, EmbeddingModel?, IndexedAtUtc?, FailedAttempts, ContentVersion, LastError?, Redaction? | None |
| `AIConversations` | Conversations of one user | Id, UserId, Title, IsStaffOnly, CreatedAtUtc, UpdatedAtUtc | UserId to AspNetUsers |
| `AIConversationMessages` | Redacted questions, and answers with their sources | Id, ConversationId, Role, Message, CreatedAtUtc, SourceMetadata? | ConversationId to AIConversations |
| `AIInvestigations` | AI reports about incidents | Id, IncidentId, RequestedByUserId, CreatedAtUtc, IncidentUpdatedAtUtc, Model, EvidenceStrength, Confidence, ReportJson | IncidentId to Incidents, RequestedByUserId to AspNetUsers |
| `AIInvestigationSources` | Sources given to the model for a report | Id, InvestigationId, SourceType, SourceId, ChunkId?, Number?, Title, PageNumber? | InvestigationId to AIInvestigations |
| `AIFeedback` | Ratings of answers and reports | Id, UserId, ResponseId, ResponseType, FeedbackType, Comments?, CreatedAtUtc | UserId to AspNetUsers |
| `AIRequestMetrics` | Speed, tokens and failures of AI calls | Id, CreatedAtUtc, CorrelationId?, Operation, Failure?, DurationMs, EmbeddingMs?, EmbeddingTokens?, VectorSearchMs?, LanguageModelMs?, LanguageModelCalls?, InputTokens?, OutputTokens? | None |

## Audit

| Table | Content | Columns | Foreign keys |
|---|---|---|---|
| `AuditLogs` | Who did what, access result and correlation ID | Id, ActorUserId?, Action, EntityType, EntityId, Details?, CreatedAtUtc, UpdatedAtUtc, CorrelationId?, Outcome? | ActorUserId to AspNetUsers |

ASP.NET Core Identity also uses `AspNetRoleClaims`, `AspNetUserClaims`, `AspNetUserLogins`, `AspNetUserTokens`. EF Core records applied migrations in `__EFMigrationsHistory`.

## Migrations

The API applies them when it starts. These were added for the AI features. They keep all existing data.

| Migration | Content |
|---|---|
| `20261226095533_AddKnowledgeBase` | Documents, chunks and jobs |
| `20261226102203_AddKnowledgeIndexing` | State of the vector index |
| `20261226105125_AddAiIndexedRecords` | Tracks incidents and problems in Qdrant |
| `20261226113504_AddIncidentIntelligence` | Technical details of incidents, demo mark, sharing of problems |
| `20261226132657_AddAiInvestigations` | Reports and their sources |
| `20261226135438_AddAiConversations` | Assistant conversations |
| `20261226144542_AddAiGovernance` | Feedback, metrics, access result and correlation ID in the audit history. Moves earlier ratings into `AIFeedback`. |
| `20261228120026_OneHistoryRowPerIncident` | Merges the history rows of each incident into one row, keeps every change in `Steps`, and deletes the extra rows |
| `20261228131809_AssignEmployeeIds` | Employee IDs such as `EMP-1001` from the sequence `EmployeeNumbers`. Gives existing accounts without one a number, in the order in which they were created |

The 13 earlier migrations belong to the original application. [DEPLOYMENT.md](DEPLOYMENT.md#migrations) shows how to review the SQL.
