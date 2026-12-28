using ResolveIT.Domain.Enums;

namespace ResolveIT.Domain.Entities;

/// <summary>A stored AI report about one incident. It never changes the incident.</summary>
public sealed class AiInvestigation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
    public string RequestedByUserId { get; set; } = string.Empty;
    public ApplicationUser RequestedBy { get; set; } = null!;
    public DateTime CreatedAtUtc { get; set; }
    /// <summary>UpdatedAtUtc of the incident when the report was written. A difference means that the report may be out of date.</summary>
    public DateTime IncidentUpdatedAtUtc { get; set; }
    public string Model { get; set; } = string.Empty;
    public string EvidenceStrength { get; set; } = string.Empty;
    public string Confidence { get; set; } = string.Empty;
    public string ReportJson { get; set; } = string.Empty;
    public ICollection<AiInvestigationSource> Sources { get; set; } = new List<AiInvestigationSource>();
}

/// <summary>A source that was given to the model. All of them are stored, because an uncited one can also influence the text.</summary>
public sealed class AiInvestigationSource
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InvestigationId { get; set; }
    public AiSourceType SourceType { get; set; }
    public Guid SourceId { get; set; }
    public Guid? ChunkId { get; set; }
    /// <summary>The number used in the report. Null when the source was not cited.</summary>
    public int? Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public int? PageNumber { get; set; }
}
