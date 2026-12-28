using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using System.Security.Claims;

namespace ResolveIT.Api.Services;

public sealed class ReportsService(ResolveItDbContext db, IncidentAccessService access) : IReportsService
{
    public async Task<ReportsSummaryResponse> GetSummaryAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var from = fromUtc.UtcDateTime;
        var to = toUtc.UtcDateTime;
        var scopedIncidents = access.ApplyReadScope(user, db.Incidents.AsNoTracking());
        if (user.IsInRole(ApplicationRoles.SupportEngineer))
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            scopedIncidents = scopedIncidents.Where(incident => incident.AssignedToUserId == userId);
        }
        var scopedIds = scopedIncidents.Select(incident => incident.Id);
        var incidents = await scopedIncidents
            .Include(incident => incident.Sla)
            .Where(incident => incident.CreatedAtUtc >= from && incident.CreatedAtUtc <= to)
            .ToListAsync(cancellationToken);

        var resolvedIncidents = await scopedIncidents
            .Where(incident => incident.ResolvedAtUtc >= from && incident.ResolvedAtUtc <= to)
            .Select(incident => new { incident.Id, incident.CreatedAtUtc, incident.ResolvedAtUtc })
            .ToListAsync(cancellationToken);
        var resolvedHistory = await db.IncidentHistory.AsNoTracking()
                .Where(history => scopedIds.Contains(history.IncidentId) && history.Steps.Any(step =>
                              step.Action == "Status changed" && step.Details == nameof(IncidentStatus.Resolved) &&
                              step.CreatedAtUtc >= from && step.CreatedAtUtc <= to))
            .Select(history => history.IncidentId)
            .ToListAsync(cancellationToken);
        var resolvedIds = resolvedIncidents.Select(incident => incident.Id)
            .Concat(resolvedHistory)
            .ToHashSet();
        var reopenedIds = (await db.IncidentHistory.AsNoTracking()
                .Where(history => scopedIds.Contains(history.IncidentId) && history.Steps.Any(step =>
                                  step.Action == "Reopened" && step.CreatedAtUtc >= from && step.CreatedAtUtc <= to))
                .Select(history => history.IncidentId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var resolvedDurations = resolvedIncidents
            .Where(incident => incident.ResolvedAtUtc.HasValue)
            .Select(incident => (incident.ResolvedAtUtc!.Value - incident.CreatedAtUtc).TotalMinutes)
            .ToList();
        var now = DateTime.UtcNow;
        var slaIncidents = incidents.Where(incident => incident.Sla is not null).ToList();
        var breached = slaIncidents.Count(incident =>
        {
            var sla = incident.Sla!;
            var resolvedAt = sla.ResolvedAtUtc ?? incident.ResolvedAtUtc;
            return sla.ResponseBreached || sla.ResolutionBreached ||
                   (!sla.RespondedAtUtc.HasValue && now > sla.ResponseDeadlineUtc) ||
                   (sla.RespondedAtUtc.HasValue && sla.RespondedAtUtc.Value > sla.ResponseDeadlineUtc) ||
                   (resolvedAt.HasValue
                       ? resolvedAt.Value > sla.ResolutionDeadlineUtc
                       : now > sla.ResolutionDeadlineUtc);
        });

        var canViewOrganizationData = IncidentAccessService.IsOrganizationOperator(user);
        var problems = db.ProblemRecords.AsNoTracking()
            .Where(problem => problem.CreatedAtUtc >= from && problem.CreatedAtUtc <= to);
        var changes = db.ChangeRequests.AsNoTracking();
        var completedChanges = canViewOrganizationData ? await changes.CountAsync(change =>
            change.Status == ChangeStatus.Completed && change.UpdatedAtUtc >= from && change.UpdatedAtUtc <= to,
            cancellationToken) : 0;
        var inProgressChanges = canViewOrganizationData ? await changes.CountAsync(change =>
            change.Status == ChangeStatus.InProgress && change.UpdatedAtUtc >= from && change.UpdatedAtUtc <= to,
            cancellationToken) : 0;
        var problemCount = canViewOrganizationData ? await problems.CountAsync(cancellationToken) : 0;
        var openProblemCount = canViewOrganizationData ? await problems.CountAsync(problem =>
            problem.Status != ProblemStatus.Resolved && problem.Status != ProblemStatus.Closed,
            cancellationToken) : 0;

        return new ReportsSummaryResponse(
            fromUtc.ToUniversalTime(),
            toUtc.ToUniversalTime(),
            incidents.Count,
            resolvedIds.Count,
            reopenedIds.Count,
            resolvedDurations.Count == 0 ? null : Math.Round(resolvedDurations.Average(), 1),
            resolvedIds.Count == 0 ? null : Math.Round(reopenedIds.Count * 100d / resolvedIds.Count, 1),
            slaIncidents.Count,
            breached,
            slaIncidents.Count == 0 ? null : Math.Round((slaIncidents.Count - breached) * 100d / slaIncidents.Count, 1),
            problemCount,
            openProblemCount,
            completedChanges,
            inProgressChanges);
    }
}
