namespace ResolveIT.Domain.Entities;

/// <summary>Speed and cost of one call to the AI service. It holds no text and no user, only numbers.</summary>
public sealed class AiRequestMetric
{
    public long Id { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    /// <summary>The same ID as in the audit history and in the logs of both services.</summary>
    public string? CorrelationId { get; set; }
    /// <summary>One of the names in AiOperations.</summary>
    public string Operation { get; set; } = string.Empty;
    /// <summary>Null when the call succeeded.</summary>
    public string? Failure { get; set; }
    /// <summary>The whole call, as measured by this API.</summary>
    public int DurationMs { get; set; }
    // Measured inside the AI service. Null when it did not report them, for example because it could not be reached.
    public int? EmbeddingMs { get; set; }
    public int? EmbeddingTokens { get; set; }
    public int? VectorSearchMs { get; set; }
    public int? LanguageModelMs { get; set; }
    public int? LanguageModelCalls { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
}
