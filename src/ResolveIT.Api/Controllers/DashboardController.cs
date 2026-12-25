using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Api.Services;
using System.Security.Claims;
using ResolveIT.Application;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize]
public class DashboardController : ControllerBase
{
    private readonly ResolveItDbContext _db;
    private readonly IncidentAccessService _access;
    public DashboardController(ResolveItDbContext db, IncidentAccessService access) { _db = db; _access = access; }

    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] int days = 30, [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null, [FromQuery] Guid? teamId = null, [FromQuery] IncidentPriority? priority = null)
    {
        var (from, to) = GetRange(days, fromUtc, toUtc);
        var incidents = await FilterIncidents(from, to, teamId, priority).Include(x => x.Sla).ToListAsync();
        var now = DateTime.UtcNow;
        var breached = incidents.Count(x => x.Sla is not null &&
            (x.Sla.ResponseBreached || x.Sla.ResolutionBreached ||
             (x.Sla.RespondedAtUtc is null && now > x.Sla.ResponseDeadlineUtc) ||
             (x.Sla.ResolvedAtUtc is null && now > x.Sla.ResolutionDeadlineUtc)));
        return Ok(new
        {
            total = incidents.Count,
            open = incidents.Count(x => x.Status is IncidentStatus.New or IncidentStatus.Assigned or IncidentStatus.Pending or IncidentStatus.Reopened),
            inProgress = incidents.Count(x => x.Status == IncidentStatus.InProgress),
            resolved = incidents.Count(x => x.Status is IncidentStatus.Resolved or IncidentStatus.Closed),
            critical = incidents.Count(x => x.Priority == IncidentPriority.P1Critical),
            unassigned = incidents.Count(x => x.AssignedToUserId is null &&
                x.Status is not IncidentStatus.Resolved and not IncidentStatus.Closed),
            activeEngineers = incidents.Where(x => x.AssignedToUserId is not null &&
                    x.Status is not IncidentStatus.Resolved and not IncidentStatus.Closed)
                .Select(x => x.AssignedToUserId).Distinct().Count(),
            slaBreached = breached,
            slaCompliance = incidents.Count == 0 ? (double?)null : Math.Round((incidents.Count - breached) * 100d / incidents.Count, 1)
        });
    }

    [HttpGet("admin-summary")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> AdminSummary(CancellationToken cancellationToken)
    {
        var incidents = _db.Incidents.AsNoTracking();
        var totalIncidents = await incidents.CountAsync(cancellationToken);
        var breached = await incidents.CountAsync(incident => incident.Sla != null &&
            (incident.Sla.ResponseBreached || incident.Sla.ResolutionBreached ||
             (incident.Sla.RespondedAtUtc == null && incident.Sla.ResponseDeadlineUtc < DateTime.UtcNow) ||
             (incident.Sla.ResolvedAtUtc == null && incident.Status != IncidentStatus.Resolved &&
              incident.Status != IncidentStatus.Closed && incident.Sla.ResolutionDeadlineUtc < DateTime.UtcNow)),
            cancellationToken);
        var slaCount = await incidents.CountAsync(incident => incident.Sla != null, cancellationToken);
        var activeUsers = _db.Users.AsNoTracking().Where(user => user.IsActive);
        var activeUserCount = await activeUsers.CountAsync(cancellationToken);
        var priorityBreakdown = await incidents.Where(incident =>
                incident.Status != IncidentStatus.Resolved && incident.Status != IncidentStatus.Closed)
            .GroupBy(incident => incident.Priority)
            .Select(group => new { priority = group.Key.ToString(), priorityValue = (int)group.Key, count = group.Count() })
            .OrderBy(item => item.priorityValue).ToListAsync(cancellationToken);

        var teams = await _db.Teams.AsNoTracking().Where(team => team.IsActive)
            .Select(team => new { team.Id, team.Name }).ToListAsync(cancellationToken);
        var currentMemberCounts = await _db.TeamMembers.AsNoTracking()
            .Where(member => member.User.IsActive)
            .GroupBy(member => member.TeamId)
            .Select(group => new { teamId = group.Key, count = group.Count() })
            .ToDictionaryAsync(item => item.teamId, item => item.count, cancellationToken);
        var legacyMemberCounts = await _db.Users.AsNoTracking().Where(user => user.IsActive && user.TeamId.HasValue &&
                !_db.TeamMembers.Any(member => member.TeamId == user.TeamId && member.UserId == user.Id))
            .GroupBy(user => user.TeamId)
            .Select(group => new { teamId = group.Key, count = group.Count() })
            .ToListAsync(cancellationToken);
        foreach (var memberCount in legacyMemberCounts)
        {
            if (memberCount.teamId is { } teamId)
                currentMemberCounts[teamId] = currentMemberCounts.GetValueOrDefault(teamId) + memberCount.count;
        }
        var teamMetrics = await incidents.Where(incident => incident.TeamId != null)
            .GroupBy(incident => incident.TeamId)
            .Select(group => new
            {
                teamId = group.Key,
                incidents = group.Count(),
                open = group.Count(incident => incident.Status != IncidentStatus.Resolved && incident.Status != IncidentStatus.Closed),
                highPriority = group.Count(incident => incident.Priority <= IncidentPriority.P2High)
            }).ToListAsync(cancellationToken);
        var teamById = teamMetrics.ToDictionary(metric => metric.teamId!.Value);
        return Ok(new
        {
            totalUsers = await _db.Users.CountAsync(cancellationToken),
            activeUsers = activeUserCount,
            totalIncidents,
            openIncidents = await incidents.CountAsync(incident =>
                incident.Status != IncidentStatus.Resolved && incident.Status != IncidentStatus.Closed, cancellationToken),
            unassignedIncidents = await incidents.CountAsync(incident =>
                incident.Status != IncidentStatus.Resolved && incident.Status != IncidentStatus.Closed &&
                incident.AssignedToUserId == null, cancellationToken),
            resolvedIncidents = await incidents.CountAsync(incident => incident.Status == IncidentStatus.Resolved, cancellationToken),
            closedIncidents = await incidents.CountAsync(incident => incident.Status == IncidentStatus.Closed, cancellationToken),
            slaBreaches = breached,
            slaCompliance = slaCount == 0 ? (double?)null : Math.Round((slaCount - breached) * 100d / slaCount, 1),
            priorityBreakdown,
            teamPerformance = teams.Select(team => new
            {
                teamId = team.Id,
                teamName = team.Name,
                incidents = teamById.TryGetValue(team.Id, out var metric) ? metric.incidents : 0,
                open = metric?.open ?? 0,
                highPriority = metric?.highPriority ?? 0,
                members = currentMemberCounts.GetValueOrDefault(team.Id)
            })
        });
    }

    [HttpGet("manager-summary")]
    [Authorize(Roles = ApplicationRoles.IncidentManager)]
    public async Task<IActionResult> ManagerSummary(CancellationToken cancellationToken)
    {
        var incidents = _access.ApplyReadScope(User, _db.Incidents.AsNoTracking());
        var active = incidents.Where(incident =>
            incident.Status != IncidentStatus.Resolved && incident.Status != IncidentStatus.Closed);
        var breachedQuery = incidents.Where(incident => incident.Sla != null &&
            (incident.Sla.ResponseBreached || incident.Sla.ResolutionBreached ||
             (incident.Sla.RespondedAtUtc == null && incident.Sla.ResponseDeadlineUtc < DateTime.UtcNow) ||
             (incident.Sla.ResolvedAtUtc == null && incident.Status != IncidentStatus.Resolved &&
              incident.Status != IncidentStatus.Closed && incident.Sla.ResolutionDeadlineUtc < DateTime.UtcNow)));
        var soon = await active.CountAsync(incident => incident.Sla != null &&
            incident.Sla.ResolutionDeadlineUtc >= DateTime.UtcNow &&
            incident.Sla.ResolutionDeadlineUtc <= DateTime.UtcNow.AddMinutes(30), cancellationToken);
        var priorityCounts = await incidents.GroupBy(incident => incident.Priority)
            .Select(group => new { priority = group.Key.ToString(), count = group.Count() })
            .ToListAsync(cancellationToken);
        var activePriorityCounts = await active.GroupBy(incident => incident.Priority)
            .Select(group => new { priority = group.Key.ToString(), priorityValue = (int)group.Key, count = group.Count() })
            .OrderBy(item => item.priorityValue).ToListAsync(cancellationToken);
        var statusCounts = await incidents.GroupBy(incident => incident.Status)
            .Select(group => new { status = group.Key.ToString(), count = group.Count() })
            .ToListAsync(cancellationToken);
        var teamRows = await incidents.Where(incident => incident.TeamId.HasValue)
            .GroupBy(incident => incident.TeamId)
            .Select(group => new
            {
                teamId = group.Key,
                incidents = group.Count(),
                active = group.Count(incident => incident.Status != IncidentStatus.Resolved && incident.Status != IncidentStatus.Closed),
                breached = group.Count(incident => incident.Sla != null &&
                    (incident.Sla.ResponseBreached || incident.Sla.ResolutionBreached ||
                     (incident.Sla.RespondedAtUtc == null && incident.Sla.ResponseDeadlineUtc < DateTime.UtcNow) ||
                     (incident.Sla.ResolvedAtUtc == null && incident.Status != IncidentStatus.Resolved &&
                      incident.Status != IncidentStatus.Closed && incident.Sla.ResolutionDeadlineUtc < DateTime.UtcNow)))
            }).ToListAsync(cancellationToken);
        var managedTeams = await _access.ApplyTeamReadScope(User, _db.Teams.AsNoTracking())
            .Where(team => team.IsActive).Select(team => new { team.Id, team.Name }).ToListAsync(cancellationToken);
        var teamMetrics = teamRows.ToDictionary(row => row.teamId!.Value);
        var teamWorkload = managedTeams.Select(team => new
        {
            teamId = team.Id, teamName = team.Name,
            incidents = teamMetrics.TryGetValue(team.Id, out var row) ? row.incidents : 0,
            active = row?.active ?? 0,
            breached = row?.breached ?? 0
        }).ToList();
        var engineerRows = await active.Where(incident => incident.AssignedToUserId != null)
            .GroupBy(incident => incident.AssignedToUserId!)
            .Select(group => new
            {
                userId = group.Key,
                teamId = group.Select(incident => incident.TeamId).FirstOrDefault(),
                assigned = group.Count(),
                critical = group.Count(incident => incident.Priority == IncidentPriority.P1Critical),
                highPriority = group.Count(incident => incident.Priority == IncidentPriority.P2High),
                breaches = group.Count(incident => incident.Sla != null &&
                    (incident.Sla.ResponseBreached || incident.Sla.ResolutionBreached ||
                     (incident.Sla.RespondedAtUtc == null && incident.Sla.ResponseDeadlineUtc < DateTime.UtcNow) ||
                     (incident.Sla.ResolvedAtUtc == null && incident.Sla.ResolutionDeadlineUtc < DateTime.UtcNow)))
            }).ToListAsync(cancellationToken);
        var engineerIds = engineerRows.Select(row => row.userId).ToList();
        var engineerNames = await _db.Users.AsNoTracking().Where(user => engineerIds.Contains(user.Id))
            .Select(user => new { user.Id, user.DisplayName, user.TeamId }).ToDictionaryAsync(user => user.Id, cancellationToken);
        var engineerWorkload = engineerRows.Select(row => new
        {
            userId = row.userId,
            displayName = engineerNames.TryGetValue(row.userId, out var user) ? user.DisplayName : "Unknown",
            teamId = row.teamId ?? user?.TeamId,
            assigned = row.assigned,
            critical = row.critical,
            highPriority = row.highPriority,
            slaBreaches = row.breaches
        }).ToList();
        var resolved = incidents.Where(incident => incident.ResolvedAtUtc != null);
        var averageResolutionMinutes = await AverageResolutionMinutesAsync(resolved, cancellationToken);
        var trendStart = DateTime.UtcNow.Date.AddDays(-6);
        var createdTrend = await incidents.Where(incident => incident.CreatedAtUtc >= trendStart)
            .GroupBy(incident => incident.CreatedAtUtc.Date)
            .Select(group => new { date = group.Key, count = group.Count() }).ToListAsync(cancellationToken);
        var resolvedTrend = await incidents.Where(incident => incident.ResolvedAtUtc >= trendStart)
            .GroupBy(incident => incident.ResolvedAtUtc!.Value.Date)
            .Select(group => new { date = group.Key, count = group.Count() }).ToListAsync(cancellationToken);
        var createdByDate = createdTrend.ToDictionary(item => item.date, item => item.count);
        var resolvedByDate = resolvedTrend.ToDictionary(item => item.date, item => item.count);
        return Ok(new
        {
            total = await incidents.CountAsync(cancellationToken),
            open = await active.CountAsync(cancellationToken),
            unassigned = await active.CountAsync(incident => incident.AssignedToUserId == null, cancellationToken),
            slaBreaches = await breachedQuery.CountAsync(cancellationToken),
            approachingSla = soon,
            averageResolutionHours = averageResolutionMinutes == 0 ? (double?)null : Math.Round(averageResolutionMinutes / 60d, 1),
            priorityBreakdown = priorityCounts,
            activePriorityBreakdown = activePriorityCounts,
            statusBreakdown = statusCounts,
            teamWorkload,
            engineerWorkload = engineerWorkload.Select(row => new
            {
                row.userId, row.displayName, row.teamId, row.assigned, row.critical,
                row.highPriority, row.slaBreaches
            }),
            trends = Enumerable.Range(0, 7).Select(offset =>
            {
                var date = trendStart.AddDays(offset);
                return new
                {
                    date,
                    created = createdByDate.TryGetValue(date, out var created) ? created : 0,
                    resolved = resolvedByDate.TryGetValue(date, out var resolvedCount) ? resolvedCount : 0
                };
            })
        });
    }

    [HttpGet("engineer-summary")]
    [Authorize(Roles = ApplicationRoles.SupportEngineer)]
    public async Task<IActionResult> EngineerSummary(CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Forbid();
        var incidents = _db.Incidents.AsNoTracking().Where(incident => incident.AssignedToUserId == userId);
        var active = incidents.Where(incident => incident.Status != IncidentStatus.Resolved && incident.Status != IncidentStatus.Closed);
        var resolved = incidents.Where(incident => incident.ResolvedAtUtc != null);
        var resolvedCount = await resolved.CountAsync(cancellationToken);
        var since = DateTime.UtcNow.AddDays(-30);
        var resolvedLast30 = resolved.Where(incident => incident.ResolvedAtUtc >= since);
        var breached = await resolvedLast30.CountAsync(incident => incident.Sla != null &&
            incident.Sla.ResolutionBreached, cancellationToken);
        var slaCount = await resolvedLast30.CountAsync(incident => incident.Sla != null, cancellationToken);
        var averageResolutionMinutes = await AverageResolutionMinutesAsync(resolved, cancellationToken);
        var averageResponseMinutes = await AverageResponseMinutesAsync(incidents, cancellationToken);
        var recentResolutionMinutes = await AverageResolutionMinutesAsync(resolvedLast30, cancellationToken);
        var resolvedByCategory = await resolvedLast30.GroupBy(incident => incident.Category)
            .Select(group => new { category = group.Key, count = group.Count() })
            .OrderByDescending(item => item.count).ToListAsync(cancellationToken);
        return Ok(new
        {
            assigned = await incidents.CountAsync(cancellationToken),
            open = await incidents.CountAsync(incident =>
                incident.Status == IncidentStatus.New || incident.Status == IncidentStatus.Assigned, cancellationToken),
            inProgress = await incidents.CountAsync(incident =>
                incident.Status == IncidentStatus.InProgress || incident.Status == IncidentStatus.Pending, cancellationToken),
            highPriority = await active.CountAsync(incident => incident.Priority <= IncidentPriority.P2High, cancellationToken),
            active = await active.CountAsync(cancellationToken),
            resolved = resolvedCount,
            resolvedLast30Days = await resolved.CountAsync(incident => incident.ResolvedAtUtc >= since, cancellationToken),
            pendingTasks = await _db.EngineerTasks.CountAsync(task => task.AssignedToUserId == userId && !task.IsCompleted, cancellationToken),
            slaBreaches = breached,
            slaCompliance = slaCount == 0 ? (double?)null : Math.Round((slaCount - breached) * 100d / slaCount, 1),
            averageResolutionHours = averageResolutionMinutes == 0 ? (double?)null : Math.Round(averageResolutionMinutes / 60d, 1),
            averageResponseMinutes = averageResponseMinutes == 0 ? (double?)null : Math.Round(averageResponseMinutes, 1),
            averageResolutionMinutesLast30 = recentResolutionMinutes == 0 ? (double?)null : Math.Round(recentResolutionMinutes, 1),
            resolvedByCategory
        });
    }

    [HttpGet("priority-breakdown")]
    public async Task<IActionResult> PriorityBreakdown([FromQuery] int days = 30, [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null, [FromQuery] Guid? teamId = null, [FromQuery] IncidentPriority? priority = null)
    {
        var (from, to) = GetRange(days, fromUtc, toUtc);
        return Ok(await FilterIncidents(from, to, teamId, priority).AsNoTracking()
            .GroupBy(x => x.Priority)
            .Select(g => new { priority = g.Key.ToString(), priorityValue = (int)g.Key, count = g.Count() })
            .OrderBy(x => x.priorityValue)
            .ToListAsync());
    }

    [HttpGet("trends")]
    public async Task<IActionResult> Trends([FromQuery] int days = 30, [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null, [FromQuery] Guid? teamId = null, [FromQuery] IncidentPriority? priority = null)
    {
        var (from, to) = GetRange(days, fromUtc, toUtc);
        var incidents = await FilterByDimensions(teamId, priority).AsNoTracking()
            .Where(x => (x.CreatedAtUtc >= from && x.CreatedAtUtc <= to) ||
                        (x.ResolvedAtUtc != null && x.ResolvedAtUtc >= from && x.ResolvedAtUtc <= to))
            .Select(x => new { x.CreatedAtUtc, x.ResolvedAtUtc })
            .ToListAsync();

        var firstDate = from.Date;
        var lastDate = to.Date;
        var daysInRange = (lastDate - firstDate).Days + 1;
        var points = Enumerable.Range(0, daysInRange).ToDictionary(
            offset => firstDate.AddDays(offset),
            _ => new TrendCounts());
        foreach (var incident in incidents)
        {
            if (incident.CreatedAtUtc >= from && incident.CreatedAtUtc <= to)
                points[incident.CreatedAtUtc.Date].Created++;
            if (incident.ResolvedAtUtc is { } resolvedAt && resolvedAt >= from && resolvedAt <= to)
                points[resolvedAt.Date].Resolved++;
        }

        return Ok(points.OrderBy(x => x.Key).Select(x => new
        {
            date = DateTime.SpecifyKind(x.Key, DateTimeKind.Utc),
            created = x.Value.Created,
            resolved = x.Value.Resolved
        }));
    }

    [HttpGet("priority-queue")]
    public async Task<IActionResult> PriorityQueue([FromQuery] int days = 30, [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null, [FromQuery] Guid? teamId = null, [FromQuery] IncidentPriority? priority = null)
    {
        var (from, to) = GetRange(days, fromUtc, toUtc);
        var active = await FilterIncidents(from, to, teamId, priority).AsNoTracking()
            .Where(x => x.Status != IncidentStatus.Resolved && x.Status != IncidentStatus.Closed)
            .GroupBy(x => x.Priority)
            .Select(g => new { Priority = g.Key, Count = g.Count() })
            .ToListAsync();
        var counts = active.ToDictionary(x => x.Priority, x => x.Count);
        var policies = await _db.SlaPolicies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Priority).ToListAsync();
        return Ok(policies.Select(policy => new
        {
            priority = policy.Priority.ToString(),
            priorityValue = (int)policy.Priority,
            responseMinutes = policy.ResponseMinutes,
            resolutionMinutes = policy.ResolutionMinutes,
            count = counts.TryGetValue(policy.Priority, out var count) ? count : 0
        }));
    }

    [HttpGet("critical-watchlist")]
    public async Task<IActionResult> CriticalWatchlist([FromQuery] int days = 30, [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null, [FromQuery] Guid? teamId = null)
    {
        var (from, to) = GetRange(days, fromUtc, toUtc);
        var incidents = await FilterIncidents(from, to, teamId, null).AsNoTracking()
            .Include(x => x.Sla)
            .Where(x => x.Priority <= IncidentPriority.P2High &&
                        x.Status != IncidentStatus.Resolved && x.Status != IncidentStatus.Closed)
            .OrderBy(x => x.Priority)
            .ThenBy(x => x.CreatedAtUtc)
            .Take(5)
            .ToListAsync();
        var assigneeIds = incidents.Where(x => x.AssignedToUserId != null).Select(x => x.AssignedToUserId!).Distinct().ToList();
        var assignees = await _db.Users.AsNoTracking().Where(x => assigneeIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName);
        var now = DateTime.UtcNow;
        return Ok(incidents.Select(x => new
        {
            x.Id,
            x.TicketNumber,
            x.Title,
            x.Category,
            priority = x.Priority.ToString(),
            priorityValue = (int)x.Priority,
            status = x.Status.ToString(),
            x.CreatedAtUtc,
            assignedTo = x.AssignedToUserId is not null && assignees.TryGetValue(x.AssignedToUserId, out var name) ? name : "Unassigned",
            resolutionDeadlineUtc = x.Sla?.ResolutionDeadlineUtc,
            resolutionRemainingMinutes = x.Sla is null ? (double?)null : Math.Round((x.Sla.ResolutionDeadlineUtc - now).TotalMinutes)
        }));
    }

    [HttpGet("team-performance")]
    public async Task<IActionResult> TeamPerformance([FromQuery] int days = 30, [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null, [FromQuery] Guid? teamId = null, [FromQuery] IncidentPriority? priority = null)
    {
        var (from, to) = GetRange(days, fromUtc, toUtc);
        var teamsQuery = _access.ApplyTeamReadScope(User, _db.Teams.AsNoTracking()).Where(team => team.IsActive);
        if (teamId.HasValue) teamsQuery = teamsQuery.Where(x => x.Id == teamId.Value);
        var teams = await teamsQuery.OrderBy(x => x.Name).ToListAsync();
        var incidents = await FilterIncidents(from, to, teamId, priority).AsNoTracking().Include(x => x.Sla)
            .Where(x => x.TeamId != null).ToListAsync();
        var now = DateTime.UtcNow;
        return Ok(teams.Select(team =>
        {
            var teamIncidents = incidents.Where(x => x.TeamId == team.Id).ToList();
            var resolved = teamIncidents.Where(x => x.ResolvedAtUtc.HasValue).ToList();
            var breached = teamIncidents.Count(x => x.Sla is not null &&
                (x.Sla.ResponseBreached || x.Sla.ResolutionBreached ||
                 (x.Sla.RespondedAtUtc is null && now > x.Sla.ResponseDeadlineUtc) ||
                 (x.Sla.ResolvedAtUtc is null && now > x.Sla.ResolutionDeadlineUtc)));
            return new
            {
                teamId = team.Id,
                teamName = team.Name,
                incidents = teamIncidents.Count,
                active = teamIncidents.Count(x => x.Status is not IncidentStatus.Resolved and not IncidentStatus.Closed),
                resolved = teamIncidents.Count(x => x.Status is IncidentStatus.Resolved or IncidentStatus.Closed),
                averageResolutionHours = resolved.Count == 0 ? (double?)null : Math.Round(resolved.Average(x => (x.ResolvedAtUtc!.Value - x.CreatedAtUtc).TotalHours), 1),
                slaCompliance = teamIncidents.Count == 0 ? (double?)null : Math.Round((teamIncidents.Count - breached) * 100d / teamIncidents.Count, 1)
            };
        }));
    }

    private IQueryable<Incident> FilterIncidents(DateTime from, DateTime to, Guid? teamId, IncidentPriority? priority)
    {
        return FilterByDimensions(teamId, priority).Where(x => x.CreatedAtUtc >= from && x.CreatedAtUtc <= to);
    }

    private IQueryable<Incident> FilterByDimensions(Guid? teamId, IncidentPriority? priority)
    {
        var query = _access.ApplyReadScope(User, _db.Incidents.AsQueryable());
        if (teamId.HasValue) query = query.Where(x => x.TeamId == teamId.Value);
        if (priority.HasValue) query = query.Where(x => x.Priority == priority.Value);
        return query;
    }

    private static (DateTime From, DateTime To) GetRange(int days, DateTime? fromUtc, DateTime? toUtc)
    {
        var to = toUtc?.ToUniversalTime() ?? DateTime.UtcNow;
        var from = fromUtc?.ToUniversalTime() ?? to.AddDays(-Math.Clamp(days, 1, 365));
        return (from, to);
    }

    private async Task<double> AverageResolutionMinutesAsync(IQueryable<Incident> incidents,
        CancellationToken cancellationToken)
    {
        var resolved = incidents.Where(incident => incident.ResolvedAtUtc != null);
        if (_db.Database.IsSqlServer())
            return await resolved.Select(incident =>
                    (double)EF.Functions.DateDiffMinute(incident.CreatedAtUtc, incident.ResolvedAtUtc!.Value))
                .DefaultIfEmpty().AverageAsync(cancellationToken);

        var timestamps = await resolved.Select(incident => new
            { incident.CreatedAtUtc, ResolvedAtUtc = incident.ResolvedAtUtc!.Value })
            .ToListAsync(cancellationToken);
        return timestamps.Count == 0 ? 0 : timestamps.Average(item =>
            (item.ResolvedAtUtc - item.CreatedAtUtc).TotalMinutes);
    }

    private async Task<double> AverageResponseMinutesAsync(IQueryable<Incident> incidents,
        CancellationToken cancellationToken)
    {
        var responded = incidents.Where(incident => incident.Sla != null &&
            incident.Sla.RespondedAtUtc != null);
        if (_db.Database.IsSqlServer())
            return await responded.Select(incident => (double)EF.Functions.DateDiffMinute(
                    incident.CreatedAtUtc, incident.Sla!.RespondedAtUtc!.Value))
                .DefaultIfEmpty().AverageAsync(cancellationToken);

        var timestamps = await responded.Select(incident => new
            { incident.CreatedAtUtc, RespondedAtUtc = incident.Sla!.RespondedAtUtc!.Value })
            .ToListAsync(cancellationToken);
        return timestamps.Count == 0 ? 0 : timestamps.Average(item =>
            (item.RespondedAtUtc - item.CreatedAtUtc).TotalMinutes);
    }

    private sealed class TrendCounts
    {
        public int Created { get; set; }
        public int Resolved { get; set; }
    }
}
