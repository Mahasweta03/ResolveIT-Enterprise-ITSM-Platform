using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Services;

/// <summary>Central resource-level access rules for incident data and workflows.</summary>
public sealed class IncidentAccessService(ResolveItDbContext db)
{
    public IQueryable<Incident> ApplyReadScope(ClaimsPrincipal user, IQueryable<Incident> query)
    {
        if (IsAdministrator(user)) return query;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return query.Where(_ => false);
        if (user.IsInRole(ApplicationRoles.IncidentManager))
            return query.Where(incident =>
                (incident.TeamId == null && incident.AssignedToUserId == null) ||
                db.Teams.Any(team => team.Id == incident.TeamId && team.TeamLeadUserId == userId));
        if (user.IsInRole(ApplicationRoles.Requester))
            return query.Where(incident => incident.CreatedByUserId == userId);
        if (user.IsInRole(ApplicationRoles.SupportEngineer))
            return query.Where(incident => incident.AssignedToUserId == userId ||
                (incident.TeamId.HasValue && (incident.TeamId == db.Users.Where(u => u.Id == userId).Select(u => u.TeamId).FirstOrDefault() ||
                    db.TeamMembers.Any(member => member.UserId == userId && member.TeamId == incident.TeamId))));
        return query.Where(_ => false);
    }

    public IQueryable<Team> ApplyTeamReadScope(ClaimsPrincipal user, IQueryable<Team> query)
    {
        if (IsAdministrator(user)) return query;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return query.Where(_ => false);
        if (user.IsInRole(ApplicationRoles.IncidentManager))
            return query.Where(team => team.TeamLeadUserId == userId);
        if (user.IsInRole(ApplicationRoles.SupportEngineer))
            return query.Where(team => team.Members.Any(member => member.Id == userId) ||
                db.TeamMembers.Any(member => member.UserId == userId && member.TeamId == team.Id));
        return query.Where(_ => false);
    }

    public async Task<bool> CanReadAsync(ClaimsPrincipal user, Incident incident, CancellationToken cancellationToken = default)
    {
        if (IsAdministrator(user)) return true;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return false;
        if (user.IsInRole(ApplicationRoles.IncidentManager))
            return (incident.TeamId is null && incident.AssignedToUserId is null) ||
                incident.TeamId.HasValue && await db.Teams.AnyAsync(
                    team => team.Id == incident.TeamId && team.TeamLeadUserId == userId, cancellationToken);
        if (user.IsInRole(ApplicationRoles.Requester)) return incident.CreatedByUserId == userId;
        if (!user.IsInRole(ApplicationRoles.SupportEngineer)) return false;

        return incident.AssignedToUserId == userId ||
            (incident.TeamId.HasValue && await IsTeamMemberAsync(userId, incident.TeamId.Value, cancellationToken));
    }

    public async Task<bool> CanWorkAsync(ClaimsPrincipal user, Incident incident, CancellationToken cancellationToken = default)
    {
        if (IsAdministrator(user)) return true;
        return user.IsInRole(ApplicationRoles.IncidentManager) || user.IsInRole(ApplicationRoles.SupportEngineer)
            ? await CanReadAsync(user, incident, cancellationToken)
            : false;
    }

    public async Task<bool> CanAccessTeamAsync(ClaimsPrincipal user, Guid teamId, CancellationToken cancellationToken = default)
    {
        if (IsAdministrator(user)) return true;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return false;
        if (user.IsInRole(ApplicationRoles.IncidentManager))
            return await db.Teams.AnyAsync(team => team.Id == teamId && team.TeamLeadUserId == userId, cancellationToken);
        return user.IsInRole(ApplicationRoles.SupportEngineer) &&
            await IsTeamMemberAsync(userId, teamId, cancellationToken);
    }

    public async Task<bool> IsTeamMemberAsync(string userId, Guid teamId, CancellationToken cancellationToken = default) =>
        await db.Users.AnyAsync(u => u.Id == userId && u.TeamId == teamId, cancellationToken) ||
        await db.TeamMembers.AnyAsync(m => m.UserId == userId && m.TeamId == teamId, cancellationToken);

    public static bool IsOrganizationOperator(ClaimsPrincipal user) =>
        user.IsInRole(ApplicationRoles.Admin) || user.IsInRole(ApplicationRoles.LegacyAdmin) || user.IsInRole(ApplicationRoles.IncidentManager);

    public static bool IsAdministrator(ClaimsPrincipal user) =>
        user.IsInRole(ApplicationRoles.Admin) || user.IsInRole(ApplicationRoles.LegacyAdmin);
}
