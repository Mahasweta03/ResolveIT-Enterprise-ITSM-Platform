using ResolveIT.Domain.Enums;

namespace ResolveIT.Application.Services;

/// <summary>Calls the internal Python AI service. Every method throws <see cref="AiServiceException"/> on failure.</summary>
public interface IAiServiceClient
{
    Task<AiSystemStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<ExtractedDocument> ExtractDocumentAsync(Stream content, KnowledgeFileType fileType, CancellationToken cancellationToken = default);
    /// <summary>Embeds and stores a document's chunks, replacing its earlier vectors. Safe to repeat.</summary>
    Task<IndexedDocument> IndexDocumentAsync(Guid documentId, IndexDocumentRequest request, CancellationToken cancellationToken = default);
    Task DeleteIndexedDocumentAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<IndexSummary> GetIndexSummaryAsync(CancellationToken cancellationToken = default);
    /// <summary>The caller must check access in SQL Server before using any result.</summary>
    Task<IReadOnlyList<VectorSearchHit>> SearchIndexAsync(VectorSearchRequest request, CancellationToken cancellationToken = default);
    /// <summary>Explains metrics in words. The metrics must come from the database, and all text must be redacted and readable for the user.</summary>
    Task<MetricsSummary> SummarizeAsync(SummarizeRequest request, CancellationToken cancellationToken = default);
    /// <summary>Writes an investigation report from this text only. It must be redacted, and the user must be allowed to read all of it.</summary>
    Task<InvestigationResult> InvestigateAsync(InvestigateRequest request, CancellationToken cancellationToken = default);
    /// <summary>Makes a follow-up question complete, using only the user's own earlier questions. The text must be redacted.</summary>
    Task<UnderstoodQuestion> UnderstandAsync(UnderstandRequest request, CancellationToken cancellationToken = default);
    /// <summary>Writes an answer from this evidence only. The user must be allowed to read all of it.</summary>
    Task<AnswerResult> AnswerAsync(AnswerRequest request, CancellationToken cancellationToken = default);
}

public sealed record AiSystemStatus(string Service, string Version, string Environment, double UptimeSeconds, string Qdrant);

public sealed record ExtractedDocument(int? PageCount, int CharacterCount, ExtractedMetadata Metadata, IReadOnlyList<ExtractedChunk> Chunks);
public sealed record ExtractedMetadata(string? Title, string? Author);
public sealed record ExtractedChunk(int Index, string Text, int? PageNumber, ExtractedChunkMetadata Metadata);
public sealed record ExtractedChunkMetadata(string? Section, int? PageEnd, int CharacterCount);

public sealed record IndexDocumentRequest(IndexMetadata Metadata, IReadOnlyList<IndexChunk> Chunks);
public sealed record IndexMetadata(string Title, string? FileType, Guid? CategoryId, string? Category, Guid? DepartmentId,
    string? Department, string ApprovalStatus, string AccessLevel, string SourceType = "knowledge_document",
    Guid? TeamId = null, string? AssigneeId = null);
public sealed record IndexChunk(Guid Id, int Index, string Text, int? PageNumber);
public sealed record IndexedDocument(string EmbeddingModel, IReadOnlyList<IndexedVector> Vectors);
public sealed record IndexedVector(Guid ChunkId, Guid VectorId);
/// <summary>Vectors per document for the current model, and documents that still have vectors from another model.</summary>
public sealed record IndexSummary(string EmbeddingModel, IReadOnlyDictionary<Guid, int> Documents, IReadOnlyList<Guid> OutdatedDocumentIds);
public sealed record VectorSearchRequest(string Query, int Limit, IReadOnlyList<string> AccessLevels, Guid? DepartmentId,
    IncidentScope? Incidents = null, IReadOnlyList<string>? ProblemLevels = null)
{
    public IReadOnlyList<string> ProblemLevels { get; init; } = ProblemLevels ?? [];
}
/// <summary>The incidents one user may read. A match on any field is enough.</summary>
public sealed record IncidentScope(bool All = false, IReadOnlyList<Guid>? TeamIds = null, bool Unassigned = false)
{
    public IReadOnlyList<Guid> TeamIds { get; init; } = TeamIds ?? [];
}
/// <summary>Score combines both searches and only gives the order. Similarity compares the meaning, from 0 to 1.</summary>
public sealed record VectorSearchHit(Guid VectorId, string SourceType, Guid DocumentId, Guid ChunkId, double Score, double Similarity = 0);

public sealed record UnderstandRequest(string Question, IReadOnlyList<string> PreviousQuestions);
public sealed record UnderstoodQuestion(string Question, string SearchQuery);
public sealed record AnswerRequest(string Question, IReadOnlyList<AnswerEvidence> Evidence);
public sealed record AnswerEvidence(string Id, string Title, string Text);
/// <summary>Outcome: answered, no_evidence, insufficient_evidence or unverified. Relevance: direct or partial, by evidence ID.
/// UsedSources: IDs of all sources the text was written from, also if not cited.</summary>
public sealed record AnswerResult(string Outcome, IReadOnlyList<AnswerStatement> Statements, IReadOnlyDictionary<string, string> Relevance,
    IReadOnlyList<string> MissingInformation, int RemovedStatements, IReadOnlyList<string>? UsedSources = null);
public sealed record AnswerStatement(string Text, IReadOnlyList<AnswerCitation> Citations);
public sealed record AnswerCitation(string EvidenceId, string Quote);

public sealed record SummarizeRequest(IReadOnlyList<AnswerEvidence> Metrics, IReadOnlyList<AnswerEvidence> Sources);
public sealed record MetricsSummary(string Model, IReadOnlyList<AnswerStatement> Patterns, IReadOnlyList<AnswerStatement> RootCauses,
    IReadOnlyList<AnswerStatement> Services, IReadOnlyList<AnswerStatement> Prevention, IReadOnlyList<AnswerStatement> Investigate, int RemovedStatements);

public sealed record InvestigateRequest(AnswerEvidence Incident, AnswerEvidence? WorkNotes, IReadOnlyList<AnswerEvidence> Evidence);
/// <summary>Relevance lists every source that was rated useful. Diagnostics and MissingInformation are suggestions without a source.</summary>
public sealed record InvestigationResult(string Model, AnswerStatement? Issue, IReadOnlyList<AnswerStatement> Symptoms,
    IReadOnlyList<InvestigationSimilarity> Similarities, IReadOnlyList<InvestigationCause> Causes, IReadOnlyList<InvestigationStep> Steps,
    AnswerStatement? NextAction, IReadOnlyList<AnswerStatement> Escalation, IReadOnlyList<string> Diagnostics,
    IReadOnlyList<string> MissingInformation, IReadOnlyDictionary<string, string> Relevance, int RemovedStatements);
public sealed record InvestigationSimilarity(string SourceId, string Text, IReadOnlyList<AnswerCitation> Citations);
public sealed record InvestigationCause(string Text, IReadOnlyList<AnswerCitation> Citations, IReadOnlyList<string> MissingInformation);
public sealed record InvestigationStep(string Text, string Explanation, bool ChangesSystem, IReadOnlyList<AnswerCitation> Citations);

public enum AiServiceFailure { Disabled, Unreachable, TimedOut, Unauthorized, InvalidResponse, DocumentRejected, DependencyUnavailable }

public sealed class AiServiceException(AiServiceFailure failure, Exception? innerException = null, string? userMessage = null)
    : Exception($"AI service call failed: {failure}.", innerException)
{
    public AiServiceFailure Failure { get; } = failure;
    /// <summary>Set for DocumentRejected and DependencyUnavailable: the reason, for administrators.</summary>
    public string? UserMessage { get; } = userMessage;
}
