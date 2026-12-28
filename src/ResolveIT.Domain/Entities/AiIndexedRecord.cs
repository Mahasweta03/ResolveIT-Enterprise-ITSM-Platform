using ResolveIT.Domain.Enums;

namespace ResolveIT.Domain.Entities;

/// <summary>Tracks which version of an incident or problem is in the vector database.</summary>
public sealed class AiIndexedRecord
{
    /// <summary>The incident or problem ID.</summary>
    public Guid SourceId { get; set; }
    public AiSourceType SourceType { get; set; }
    /// <summary>UpdatedAtUtc of the source when it was last sent. A difference means it must be sent again.</summary>
    public DateTime SourceUpdatedAtUtc { get; set; }
    public int VectorCount { get; set; }
    /// <summary>Null until indexing succeeds.</summary>
    public string? EmbeddingModel { get; set; }
    public DateTime? IndexedAtUtc { get; set; }
    public int FailedAttempts { get; set; }
    public string? LastError { get; set; }
    /// <summary>Version of the text layout and the redaction rules. A difference means it must be sent again.</summary>
    public string ContentVersion { get; set; } = string.Empty;
    /// <summary>What kind of data was removed before sending, and how much.</summary>
    public string? Redaction { get; set; }
}
