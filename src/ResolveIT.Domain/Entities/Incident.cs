using ResolveIT.Domain.Common;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Domain.Entities;

public class Incident : BaseEntity
{
    public string TicketNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    // Kept in the API and row for backward compatibility; the composite foreign key guarantees it matches the lookup record.
    public string Category { get; set; } = string.Empty;
    public IncidentCategory CategoryRecord { get; set; } = null!;
    public IncidentPriority Priority { get; set; } = IncidentPriority.P3Medium;
    public IncidentStatus Status { get; set; } = IncidentStatus.New;
    public string CreatedByUserId { get; set; } = string.Empty;
    public ApplicationUser? CreatedBy { get; set; }
    public string? AssignedToUserId { get; set; }
    public ApplicationUser? AssignedTo { get; set; }
    public Guid? TeamId { get; set; }
    public Team? Team { get; set; }
    public string? ResolutionSummary { get; set; }
    public string? Application { get; set; }
    public string? ErrorMessage { get; set; }
    public string? RootCause { get; set; }
    public string? TroubleshootingSteps { get; set; }
    /// <summary>Invented for demonstrations. Never a real incident.</summary>
    public bool IsDemoData { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
    public IncidentSla? Sla { get; set; }
    public ICollection<IncidentComment> Comments { get; set; } = new List<IncidentComment>();
    public IncidentHistory? History { get; set; }
}

public class IncidentCategory
{
    public Guid CategoryId { get; set; } = Guid.NewGuid();
    public string CategoryName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<Incident> Incidents { get; set; } = new List<Incident>();
}

public class IncidentSla : BaseEntity
{
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
    public Guid SlaPolicyId { get; set; }
    public SlaPolicy SlaPolicy { get; set; } = null!;
    public DateTime ResponseDeadlineUtc { get; set; }
    public DateTime ResolutionDeadlineUtc { get; set; }
    public DateTime? RespondedAtUtc { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public bool ResponseBreached { get; set; }
    public bool ResolutionBreached { get; set; }
}

public class IncidentComment : BaseEntity
{
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
    public string AuthorUserId { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool IsInternal { get; set; }
}

/// <summary>One row per incident. The row shows the current status and the latest change; Steps keeps every change.</summary>
public class IncidentHistory : BaseEntity
{
    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;
    /// <summary>Always the same as the status of the incident.</summary>
    public IncidentStatus Status { get; set; } = IncidentStatus.New;
    public string ActorUserId { set; get; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? Details { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    /// <summary>Every change, oldest first. Stored as JSON in one column.</summary>
    public List<IncidentHistoryStep> Steps { get; set; } = [];

    public IncidentHistoryStep Record(IncidentStatus status, string actorUserId, string action, string? details, DateTime now,
        string? oldValue = null, string? newValue = null)
    {
        var step = new IncidentHistoryStep
        {
            ActorUserId = actorUserId, Action = action, Details = details, OldValue = oldValue, NewValue = newValue, CreatedAtUtc = now
        };
        if (Steps.Count == 0) CreatedAtUtc = now;
        Steps.Add(step);
        (Status, ActorUserId, Action, Details, OldValue, NewValue, UpdatedAtUtc) = (status, actorUserId, action, details, oldValue, newValue, now);
        return step;
    }
}

public class IncidentHistoryStep
{
    public Guid StepId { get; set; } = Guid.NewGuid();
    public string ActorUserId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? Details { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
