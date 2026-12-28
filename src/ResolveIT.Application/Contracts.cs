using ResolveIT.Domain.Enums;
using System.ComponentModel.DataAnnotations;

namespace ResolveIT.Application;

public record CreateIncidentRequest([param: Required, StringLength(200, MinimumLength = 3)] string Title,
    [param: Required, StringLength(8000, MinimumLength = 3)] string Description,
    [param: Required, StringLength(100)] string Category, IncidentPriority Priority, Guid? TeamId,
    [param: StringLength(120)] string? Application = null, [param: StringLength(4000)] string? ErrorMessage = null);
public record UpdateIncidentRequest([param: Required, StringLength(200, MinimumLength = 3)] string Title,
    [param: Required, StringLength(8000, MinimumLength = 3)] string Description,
    [param: Required, StringLength(100)] string Category, IncidentPriority Priority);
public record AssignIncidentRequest(string? EngineerUserId, Guid? TeamId, string? AssignedByUserId = null,
    [param: StringLength(2000)] string? AssignmentInstructions = null);
public record BulkAssignTeamRequest(IReadOnlyList<Guid> IncidentIds, Guid TeamId);
public record TeamWriteRequest([param: Required, StringLength(120, MinimumLength = 2)] string Name,
    [param: StringLength(1000)] string? Description, string? TeamLeadUserId = null, bool IsActive = true);
public record TeamMemberRequest(string UserId);
public record IncidentAssignmentRequest(string? AssignedToUserId, string? AssignedByUserId, Guid? TeamId,
    string? AssignmentInstructions = null);
public record JobCategoryWriteRequest([param: Required, StringLength(120, MinimumLength = 2)] string CategoryName,
    [param: StringLength(1000)] string? Description, bool IsActive = true);
public record IncidentCategoryWriteRequest([param: Required, StringLength(100, MinimumLength = 2)] string CategoryName,
    [param: StringLength(1000)] string? Description, bool IsActive = true);
/// <summary>Payload for creating or updating a department.</summary>
public sealed record DepartmentWriteRequest(
    [param: Required, StringLength(120, MinimumLength = 2)] string Name,
    bool IsActive = true);
public record StatusRequest(IncidentStatus Status, [param: StringLength(8000)] string? ResolutionSummary = null);
public record ResolveIncidentRequest(
    [param: Required, StringLength(8000, MinimumLength = 3)] string ResolutionSummary,
    [param: StringLength(120)] string? Application = null, [param: StringLength(4000)] string? ErrorMessage = null,
    [param: StringLength(4000)] string? RootCause = null, [param: StringLength(8000)] string? TroubleshootingSteps = null);
public record ProblemSharingRequest(bool Approved, ProblemSharing Sharing);
public record CommentRequest([param: Required, StringLength(8000, MinimumLength = 1)] string Body, bool IsInternal = false);
public record UserUpdateRequest([param: Required, StringLength(200, MinimumLength = 1)] string DisplayName, bool IsActive, Guid? TeamId,
    [param: StringLength(120)] string? Department = null, [param: StringLength(120)] string? JobTitle = null,
    [param: StringLength(50)] string? Role = null);
public record SlaPolicyWriteRequest(IncidentPriority Priority, [param: Required, StringLength(100)] string Name,
    int ResponseMinutes, int ResolutionMinutes, bool IsActive = true);
public record ProblemWriteRequest([param: Required, StringLength(200, MinimumLength = 3)] string Title,
    [param: Required, StringLength(8000, MinimumLength = 3)] string Description,
    string? RootCause, string? Workaround, string? PermanentSolution, ProblemStatus Status = ProblemStatus.Investigating, string? OwnerUserId = null);
public record ChangeWriteRequest([param: Required, StringLength(200, MinimumLength = 3)] string Title,
    [param: Required, StringLength(8000, MinimumLength = 3)] string Description,
    [param: Required, StringLength(4000)] string BusinessJustification,
    [param: Required, StringLength(4000)] string RiskAssessment,
    [param: Required, StringLength(4000)] string ImpactAssessment,
    [param: Required, StringLength(8000)] string ImplementationPlan,
    [param: Required, StringLength(8000)] string RollbackPlan,
    DateTime? PlannedStartUtc, DateTime? PlannedEndUtc);
public record AuthRequest([param: Required, EmailAddress] string Email, [param: Required] string Password);
public record RegisterRequest(string DisplayName, string Email, string Password);
public sealed record CreateUserRequest(
    [param: Required, StringLength(200, MinimumLength = 2)] string DisplayName,
    [param: Required, EmailAddress, StringLength(256)] string Email,
    [param: StringLength(100)] string? EmployeeId,
    [param: StringLength(120)] string? Department,
    [param: Required, StringLength(50)] string Role,
    Guid? TeamId = null,
    [param: StringLength(120)] string? JobTitle = null,
    string OnboardingMethod = "activationLink",
    bool ActivateImmediately = true);
public sealed record CompleteAccountSetupRequest(
    [param: Required] string UserId,
    [param: Required] string Token,
    [param: Required, StringLength(128, MinimumLength = 12)] string Password);
public sealed record PasswordRecoveryRequest([param: Required, EmailAddress] string Email);
public sealed record ResetPasswordRequest(
    [param: Required] string UserId,
    [param: Required] string Token,
    [param: Required, StringLength(128, MinimumLength = 12)] string Password);
public sealed record ChangePasswordRequest(
    [param: Required] string CurrentPassword,
    [param: Required, StringLength(128, MinimumLength = 12)] string NewPassword);
public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
public record IncidentSlaSummary(DateTime ResponseDeadlineUtc, DateTime ResolutionDeadlineUtc, bool ResponseBreached, bool ResolutionBreached);
public record IncidentListItem(Guid Id, string TicketNumber, string Title, string Category, IncidentPriority Priority, IncidentStatus Status,
    string CreatedByUserId, string? AssignedToUserId, Guid? TeamId, DateTime CreatedAtUtc, DateTime UpdatedAtUtc,
    string? AssignedToDisplayName = null, string? TeamName = null, DateTime? ResolutionDeadlineUtc = null,
    DateTime? ResolvedAtUtc = null, double? ResolutionRemainingMinutes = null, bool SlaBreached = false);
public record IncidentCommentItem(Guid Id, string AuthorUserId, string Body, bool IsInternal, DateTime CreatedAtUtc);
public record IncidentHistoryItem(Guid Id, string ActorUserId, string Action, string? Details, DateTime CreatedAtUtc, string? OldValue = null, string? NewValue = null);
public record IncidentDetailsItem(Guid Id, string TicketNumber, string Title, string Description, string Category, IncidentPriority Priority,
    IncidentStatus Status, string CreatedByUserId, string? AssignedToUserId, Guid? TeamId, DateTime CreatedAtUtc, DateTime UpdatedAtUtc,
    DateTime? ResolvedAtUtc, IncidentSlaSummary? Sla, IReadOnlyList<IncidentCommentItem> Comments, IReadOnlyList<IncidentHistoryItem> History,
    string? AssignedToDisplayName = null, string? TeamName = null, double? ResolutionRemainingMinutes = null, bool SlaBreached = false,
    string? ResolutionSummary = null, string? Application = null, string? ErrorMessage = null, string? RootCause = null,
    string? TroubleshootingSteps = null, bool IsDemoData = false);
/// <summary>Represents an incident linked to a problem record.</summary>
public sealed record ProblemIncidentLinkResponse(Guid Id, Guid IncidentId);
/// <summary>Represents a problem record and its linked incident identifiers.</summary>
public sealed record ProblemRecordResponse(Guid Id, string Title, string Description, string? RootCause, string? Workaround,
    string? PermanentSolution, ProblemStatus Status, string? OwnerUserId, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<ProblemIncidentLinkResponse> IncidentLinks, bool IsApproved, ProblemSharing Sharing, DateTimeOffset? ApprovedAtUtc);
/// <summary>Represents a paged collection of problem records.</summary>
public sealed record ProblemRecordListResponse(IReadOnlyList<ProblemRecordResponse> Items, int Total, int Page, int PageSize);
/// <summary>Payload for updating the signed-in user's profile.</summary>
public sealed record UpdateProfileRequest
{
    [Required, MaxLength(200)]
    public required string DisplayName { get; init; }
    [MaxLength(100)]
    public string? EmployeeId { get; init; }
    [MaxLength(120)]
    public string? Department { get; init; }
}
/// <summary>Represents the signed-in user's profile.</summary>
public sealed record UserProfileResponse(string Id, string DisplayName, string? Email, IReadOnlyList<string> Roles,
    string? EmployeeId = null, string? Department = null, bool MustChangePassword = false);
/// <summary>Represents an approval on a change request.</summary>
public sealed record ChangeApprovalResponse(Guid Id, string ApproverUserId, bool IsApproved, string? Comments, DateTimeOffset CreatedAtUtc);
/// <summary>Represents a change request and its approval history.</summary>
public sealed record ChangeRequestResponse(Guid Id, string Title, string Description, string BusinessJustification, string RiskAssessment,
    string ImpactAssessment, string ImplementationPlan, string RollbackPlan, DateTimeOffset? PlannedStartUtc, DateTimeOffset? PlannedEndUtc,
    ChangeStatus Status, string RequestedByUserId, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<ChangeApprovalResponse> Approvals);
/// <summary>Contains operational report metrics for a selected UTC date range.</summary>
public sealed record ReportsSummaryResponse(
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    int TotalIncidents,
    int ResolvedIncidents,
    int ReopenedIncidents,
    double? MeanTimeToResolveMinutes,
    double? ReopenedRate,
    int SlaEvaluated,
    int SlaBreaches,
    double? SlaCompliance,
    int ProblemRecords,
    int OpenProblemRecords,
    int ChangesCompleted,
    int ChangesInProgress);
