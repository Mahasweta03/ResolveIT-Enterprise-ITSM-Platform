using ResolveIT.Domain.Common;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Domain.Entities;

public class ChangeRequest : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BusinessJustification { get; set; } = string.Empty;
    public string RiskAssessment { get; set; } = string.Empty;
    public string ImpactAssessment { get; set; } = string.Empty;
    public string ImplementationPlan { get; set; } = string.Empty;
    public string RollbackPlan { get; set; } = string.Empty;
    public DateTime? PlannedStartUtc { get; set; }
    public DateTime? PlannedEndUtc { get; set; }
    public ChangeStatus Status { get; set; } = ChangeStatus.Draft;
    public string RequestedByUserId { get; set; } = string.Empty;
    public ApplicationUser? RequestedBy { get; set; }
    public ICollection<ChangeApproval> Approvals { get; set; } = new List<ChangeApproval>();
}

public class ChangeApproval : BaseEntity
{
    public Guid ChangeRequestId { get; set; }
    public ChangeRequest ChangeRequest { get; set; } = null!;
    public string ApproverUserId { get; set; } = string.Empty;
    public ApplicationUser? Approver { get; set; }
    public bool IsApproved { get; set; }
    public string? Comments { get; set; }
}
