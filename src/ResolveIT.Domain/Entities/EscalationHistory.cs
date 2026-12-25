using ResolveIT.Domain.Common;

namespace ResolveIT.Domain.Entities;

public class EscalationHistory : BaseEntity
{
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
    public string EventKey { get; set; } = string.Empty;
    public string SlaStage { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public DateTime DeadlineUtc { get; set; }
}
