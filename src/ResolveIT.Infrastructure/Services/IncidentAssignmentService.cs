using System.Data;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Services;

public sealed class IncidentAssignmentService(ResolveItDbContext db, IIncidentNotificationService notifications,
    IAuditLogService audit) : IIncidentAssignmentService
{
    private static readonly SemaphoreSlim AssignmentLock = new(1, 1);

    public async Task<IncidentAssignment> AssignAsync(Guid incidentId, IncidentAssignmentRequest request, string assignedByUserId,
        CancellationToken cancellationToken = default)
    {
        var instructions = string.IsNullOrWhiteSpace(request.AssignmentInstructions)
            ? null
            : request.AssignmentInstructions.Trim();
        if (instructions?.Length > 2000)
            throw new InvalidOperationException("Assignment instructions cannot exceed 2000 characters.");

        if (!await db.Users.AnyAsync(user => user.Id == assignedByUserId && user.IsActive, cancellationToken))
            throw new InvalidOperationException("The assigning user does not exist or is inactive.");

        var incident = await db.Incidents.FirstOrDefaultAsync(item => item.Id == incidentId, cancellationToken)
            ?? throw new KeyNotFoundException("Incident not found.");
        if (request.TeamId.HasValue && !await db.Teams.AnyAsync(team => team.Id == request.TeamId && team.IsActive, cancellationToken))
            throw new InvalidOperationException("The selected team does not exist or is inactive.");

        ApplicationUser? assignee = null;
        if (!string.IsNullOrWhiteSpace(request.AssignedToUserId))
        {
            assignee = await db.Users.FirstOrDefaultAsync(user => user.Id == request.AssignedToUserId && user.IsActive, cancellationToken)
                ?? throw new InvalidOperationException("The assigned engineer does not exist or is inactive.");
            var isSupportEngineer = await (from userRole in db.UserRoles
                join role in db.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == assignee.Id && role.Name == ApplicationRoles.SupportEngineer
                select userRole.UserId).AnyAsync(cancellationToken);
            if (!isSupportEngineer)
                throw new InvalidOperationException("The selected assignee does not have the SupportEngineer role.");
            if (!request.TeamId.HasValue)
                throw new InvalidOperationException("Select a team for the assigned engineer.");
            var teamId = request.TeamId.Value;
            var isMember = await db.TeamMembers.AnyAsync(member => member.TeamId == teamId && member.UserId == assignee.Id, cancellationToken) ||
                           await db.Users.AnyAsync(user => user.Id == assignee.Id && user.TeamId == teamId, cancellationToken);
            if (!isMember)
                throw new InvalidOperationException("The assigned engineer is not a member of the selected team.");
        }

        await AssignmentLock.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                : null;

            var now = DateTime.UtcNow;
            var currentAssignments = await db.IncidentAssignments
                .Where(assignment => assignment.IncidentId == incidentId && assignment.IsCurrent)
                .ToListAsync(cancellationToken);
            var wasPreviouslyAssigned = currentAssignments.Count > 0 ||
                await db.IncidentAssignments.AnyAsync(assignment => assignment.IncidentId == incidentId, cancellationToken);
            var currentAssignment = currentAssignments.SingleOrDefault();
            if (currentAssignment is not null &&
                currentAssignment.AssignedToUserId == assignee?.Id &&
                currentAssignment.TeamId == request.TeamId)
            {
                if (instructions is not null && currentAssignment.AssignmentInstructions != instructions)
                {
                    currentAssignment.AssignmentInstructions = instructions;
                    await db.SaveChangesAsync(cancellationToken);
                }
                return currentAssignment;
            }

            foreach (var current in currentAssignments) current.IsCurrent = false;

            var assignment = new IncidentAssignment
            {
                IncidentId = incidentId,
                AssignedToUserId = assignee?.Id,
                AssignedByUserId = assignedByUserId,
                TeamId = request.TeamId,
                AssignmentInstructions = instructions,
                AssignedAtUtc = now,
                IsCurrent = true
            };
            incident.AssignedToUserId = assignment.AssignedToUserId;
            incident.TeamId = assignment.TeamId;
            if ((incident.TeamId.HasValue || incident.AssignedToUserId is not null) &&
                incident.Status is IncidentStatus.New or IncidentStatus.Reopened)
                incident.Status = IncidentStatus.Assigned;
            else if (!incident.TeamId.HasValue && incident.AssignedToUserId is null && incident.Status == IncidentStatus.Assigned)
                incident.Status = IncidentStatus.New;
            incident.UpdatedAtUtc = now;
            db.IncidentAssignments.Add(assignment);
            if (assignee is not null)
                await notifications.AddAsync([assignee.Id], $"incident:{incident.Id}:assignment:{assignment.AssignmentId}",
                    wasPreviouslyAssigned ? "Incident reassigned" : "Incident assigned",
                    $"{incident.TicketNumber}: {incident.Title}", $"/incidents/{incident.Id}", now, cancellationToken);
            var history = new IncidentHistory
            {
                IncidentId = incidentId,
                ActorUserId = assignedByUserId,
                Action = assignment.AssignedToUserId is null && assignment.TeamId is null ? "Unassigned" : "Assigned",
                OldValue = string.Join(":", currentAssignments.Select(current => $"{current.TeamId}:{current.AssignedToUserId}")),
                NewValue = $"{assignment.TeamId}:{assignment.AssignedToUserId}",
                Details = assignment.AssignedToUserId is null && assignment.TeamId is null ? "Incident unassigned" : "Incident assignment updated",
                CreatedAtUtc = now
            };
            db.IncidentHistory.Add(history);
            audit.Record(assignedByUserId, wasPreviouslyAssigned ? "Incident reassigned" : "Incident assigned",
                "Incident", incident.Id.ToString(),
                $"Team: {assignment.TeamId?.ToString() ?? "none"}; engineer: {assignment.AssignedToUserId ?? "none"}",
                now);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return assignment;
        }
        finally
        {
            AssignmentLock.Release();
        }
    }
}
