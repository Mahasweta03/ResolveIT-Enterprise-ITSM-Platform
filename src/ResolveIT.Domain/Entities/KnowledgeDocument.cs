using ResolveIT.Domain.Common;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Domain.Entities;

/// <summary>A knowledge base file. CreatedAtUtc is the upload time.</summary>
public sealed class KnowledgeDocument : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public KnowledgeFileType FileType { get; set; }
    public long FileSize { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    public IncidentCategory Category { get; set; } = null!;
    public Guid? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public string UploadedByUserId { get; set; } = string.Empty;
    public ApplicationUser UploadedBy { get; set; } = null!;
    public KnowledgeAccessLevel AccessLevel { get; set; } = KnowledgeAccessLevel.StaffOnly;
    public KnowledgeApprovalStatus ApprovalStatus { get; set; } = KnowledgeApprovalStatus.Draft;
    public string? ReviewedByUserId { get; set; }
    public ApplicationUser? ReviewedBy { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? ReviewComment { get; set; }
    public DocumentProcessingStatus ProcessingStatus { get; set; } = DocumentProcessingStatus.Queued;
    public string? ProcessingError { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
    public int? PageCount { get; set; }
    /// <summary>Title and author found inside the file, as JSON.</summary>
    public string? Metadata { get; set; }
    public VectorIndexingStatus IndexingStatus { get; set; }
    /// <summary>Also set while Pending, when an outage delays indexing.</summary>
    public string? IndexingError { get; set; }
    public int IndexingAttempts { get; set; }
    public DateTime? IndexedAtUtc { get; set; }
    /// <summary>Approval status stored with the vectors. When it differs from ApprovalStatus, the vectors need an update.</summary>
    public KnowledgeApprovalStatus? IndexedApprovalStatus { get; set; }
    /// <summary>Model and vector size, for example text-embedding-3-small@1536.</summary>
    public string? EmbeddingModel { get; set; }
    public ICollection<DocumentChunk> Chunks { get; set; } = new List<DocumentChunk>();
    public ICollection<AiIndexingJob> Jobs { get; set; } = new List<AiIndexingJob>();
}

public sealed class DocumentChunk
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentId { get; set; }
    public KnowledgeDocument Document { get; set; } = null!;
    public int ChunkIndex { get; set; }
    public string ChunkText { get; set; } = string.Empty;
    /// <summary>Page the chunk starts on. Null for DOCX and TXT, which have no fixed pages.</summary>
    public int? PageNumber { get; set; }
    /// <summary>Section, last page and length, as JSON.</summary>
    public string? Metadata { get; set; }
    /// <summary>Set once the chunk is embedded and stored in the vector database.</summary>
    public string? VectorId { get; set; }
}

public sealed class AiIndexingJob : BaseEntity
{
    public Guid DocumentId { get; set; }
    public KnowledgeDocument Document { get; set; } = null!;
    public IndexingJobStatus JobStatus { get; set; } = IndexingJobStatus.Queued;
    public int FailedAttempts { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string? ErrorMessage { get; set; }
}
