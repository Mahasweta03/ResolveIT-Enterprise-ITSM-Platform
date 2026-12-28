using System.ComponentModel.DataAnnotations;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Application;

public sealed record KnowledgeStatusRequest([param: Required] KnowledgeApprovalStatus? Status,
    [param: StringLength(1000)] string? Comment = null);

/// <summary>Enum values are sent as names. Admin-only fields are null for other users.</summary>
public sealed record KnowledgeDocumentItem(Guid Id, string Title, string FileName, string FileType, long FileSize,
    Guid CategoryId, string Category, Guid? DepartmentId, string? Department, string AccessLevel, DateTime UploadedAtUtc,
    string? UploadedBy, string? ApprovalStatus, string? ProcessingStatus, string? ProcessingError,
    string? IndexingStatus, string? IndexingError);

public sealed record KnowledgeDocumentDetails(KnowledgeDocumentItem Document, int? PageCount, string? Metadata,
    string? ReviewedBy, DateTime? ReviewedAtUtc, string? ReviewComment, DateTime? ProcessedAtUtc,
    int ChunkCount, int EmbeddedChunkCount, string? EmbeddingModel, DateTime? IndexedAtUtc, IReadOnlyList<IndexingJobItem> Jobs);

public sealed record IndexingJobItem(Guid Id, string JobStatus, DateTime QueuedAtUtc, DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc, string? ErrorMessage);

public sealed record DocumentChunkItem(Guid Id, int ChunkIndex, string ChunkText, int? PageNumber, string? Metadata, bool IsEmbedded);

public sealed record KnowledgeSearchRequest(
    [param: Required, StringLength(1000, MinimumLength = 2)] string Query, [param: Range(1, 20)] int Limit = 5);

/// <summary>Score only orders the results of one search. It is not a probability.</summary>
public sealed record KnowledgeSearchResult(Guid DocumentId, string Title, Guid ChunkId, int? PageNumber, string Text, double Score);

public sealed record AskRequest([param: Required, StringLength(1000, MinimumLength = 3)] string Question, bool IncludeWorkNotes = false);

/// <summary>The answer is plain text. Numbers in square brackets refer to the sources. SearchedFor is set when the question was completed.</summary>
public sealed record AskResponse(bool Answered, string Answer, IReadOnlyList<AskSource> Sources, IReadOnlyList<string> Limitations,
    AnswerConfidence Confidence, string? SearchedFor = null);

/// <summary>Relevance is Direct or Partial: how well the source answers the question. Quotes are exact text from the source.</summary>
public sealed record AskSource(int Number, string Type, Guid SourceId, string Title, string? Reference, int? PageNumber, Guid? ChunkId,
    string Relevance, IReadOnlyList<string> Quotes, bool IsDemoData);

/// <summary>RelevanceScore is from 0 to 1 and compares the meaning of the texts. It does not say that the cause is the same.</summary>
public sealed record SimilarIncident(Guid Id, string TicketNumber, string Title, string Category, string? Application, string? TeamName,
    string? RootCause, string? Resolution, DateTime? ResolvedAtUtc, double RelevanceScore, bool IsDemoData);
public sealed record SimilarIncidentsResponse(IReadOnlyList<SimilarIncident> Items, string Note);

/// <summary>Eligible counts finished incidents and approved problems.</summary>
public sealed record AiIndexStatus(int Eligible, int Indexed, IReadOnlyList<AiIndexFailure> Failed);
public sealed record AiIndexFailure(Guid SourceId, string Type, string? Error);

/// <summary>Level is High, Medium, Low or None. It follows fixed rules about the evidence and is not a probability.</summary>
public sealed record AnswerConfidence(string Level, string Explanation);
