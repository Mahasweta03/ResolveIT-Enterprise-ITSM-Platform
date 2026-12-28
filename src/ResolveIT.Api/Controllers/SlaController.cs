using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Application;
using ResolveIT.Api.Services;
using System.Security.Claims;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/sla")]
[Authorize]
public class SlaController : ControllerBase
{
    private readonly ResolveItDbContext _db;
    private readonly IncidentAccessService _access;
    public SlaController(ResolveItDbContext db, IncidentAccessService access) { _db = db; _access = access; }

    [HttpGet("policies")]
    [Authorize(Roles = ApplicationRoles.Internal + "," + ApplicationRoles.Requester)]
    public async Task<IActionResult> Policies() => Ok(await _db.SlaPolicies.AsNoTracking().ToListAsync());

    [HttpPost("policies")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Create(SlaPolicyWriteRequest request)
    {
        if (!Enum.IsDefined(request.Priority) || request.ResponseMinutes <= 0 || request.ResolutionMinutes <= 0)
            return BadRequest(new { message = "Choose a valid priority and positive response and resolution targets." });
        if (await _db.SlaPolicies.AnyAsync(policy => policy.Priority == request.Priority))
            return Conflict(new { message = "A policy already exists for this priority." });
        var policy = new SlaPolicy { Priority = request.Priority, Name = request.Name.Trim(), ResponseMinutes = request.ResponseMinutes,
            ResolutionMinutes = request.ResolutionMinutes, IsActive = request.IsActive };
        _db.SlaPolicies.Add(policy); await _db.SaveChangesAsync(); return Ok(policy);
    }

    [HttpPut("policies/{id:guid}")]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin)]
    public async Task<IActionResult> Update(Guid id, SlaPolicyWriteRequest request)
    {
        var policy = await _db.SlaPolicies.FindAsync(id); if (policy is null) return NotFound();
        if (!Enum.IsDefined(request.Priority) || request.ResponseMinutes <= 0 || request.ResolutionMinutes <= 0)
            return BadRequest(new { message = "Choose a valid priority and positive response and resolution targets." });
        if (request.Priority != policy.Priority && await _db.SlaPolicies.AnyAsync(other => other.Priority == request.Priority && other.Id != id))
            return Conflict(new { message = "A policy already exists for this priority." });
        policy.Priority = request.Priority;
        policy.Name = request.Name; policy.ResponseMinutes = request.ResponseMinutes; policy.ResolutionMinutes = request.ResolutionMinutes;
        policy.IsActive = request.IsActive; policy.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(); return Ok(policy);
    }

    [HttpGet("overview")]
    public async Task<IActionResult> Overview()
    {
        var incidentIds = _access.ApplyReadScope(User, _db.Incidents.AsNoTracking()).Select(x => x.Id);
        var slas = await _db.IncidentSlas.AsNoTracking().Where(x => incidentIds.Contains(x.IncidentId)).ToListAsync();
        var now = DateTime.UtcNow;
        return Ok(new
        {
            total = slas.Count,
            responseBreached = slas.Count(x => x.RespondedAtUtc is null && now > x.ResponseDeadlineUtc),
            resolutionBreached = slas.Count(x => x.ResolvedAtUtc is null && now > x.ResolutionDeadlineUtc),
            compliance = slas.Count == 0 ? 100 : Math.Round(slas.Count(x => !x.ResponseBreached && !x.ResolutionBreached) * 100d / slas.Count, 1)
        });
    }

    [HttpGet("monitor")]
    public async Task<IActionResult> Monitor()
    {
        var now = DateTime.UtcNow;
        var incidentIds = _access.ApplyReadScope(User, _db.Incidents.AsNoTracking()).Select(x => x.Id);
        var slas = await _db.IncidentSlas.AsNoTracking().Where(x => incidentIds.Contains(x.IncidentId))
            .Include(x => x.Incident)
            .ThenInclude(x => x.Team)
            .ToListAsync();
        var activeSlas = slas.Where(x => x.Incident.Status is not IncidentStatus.Resolved and not IncidentStatus.Closed)
            .ToList();
        var userIds = activeSlas
            .SelectMany(x => new[] { x.Incident.AssignedToUserId, x.Incident.CreatedByUserId })
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .ToArray();
        var users = await _db.Users.AsNoTracking()
            .Where(x => userIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName);

        Func<IncidentSla, bool> responseBreached = sla => sla.ResponseBreached ||
            (sla.RespondedAtUtc is null && sla.ResponseDeadlineUtc < now) ||
            (sla.RespondedAtUtc.HasValue && sla.RespondedAtUtc.Value > sla.ResponseDeadlineUtc);
        Func<IncidentSla, bool> resolutionBreached = sla =>
        {
            var resolvedAt = sla.ResolvedAtUtc ?? sla.Incident.ResolvedAtUtc;
            return sla.ResolutionBreached ||
                (!resolvedAt.HasValue && sla.ResolutionDeadlineUtc < now) ||
                (resolvedAt.HasValue && resolvedAt.Value > sla.ResolutionDeadlineUtc);
        };
        Func<IncidentSla, bool> atRisk = sla =>
            (!sla.RespondedAtUtc.HasValue && sla.ResponseDeadlineUtc >= now && sla.ResponseDeadlineUtc <= now.AddMinutes(30)) ||
            (!sla.ResolvedAtUtc.HasValue && sla.ResolutionDeadlineUtc >= now && sla.ResolutionDeadlineUtc <= now.AddMinutes(30));
        var breachedActiveIds = activeSlas.Where(x => responseBreached(x) || resolutionBreached(x))
            .Select(x => x.IncidentId).Distinct().ToHashSet();
        var evaluatedResponses = slas.Where(x => x.RespondedAtUtc.HasValue || x.ResponseDeadlineUtc < now).ToList();
        var evaluatedResolutions = slas.Where(x => x.ResolvedAtUtc.HasValue ||
            x.Incident.ResolvedAtUtc.HasValue || x.ResolutionDeadlineUtc < now).ToList();
        var responseMetCount = evaluatedResponses.Count(x => !responseBreached(x));
        var resolutionMetCount = evaluatedResolutions.Count(x => !resolutionBreached(x));
        var activeRows = activeSlas
            .OrderBy(x => new[]
            {
                x.RespondedAtUtc.HasValue ? DateTime.MaxValue : x.ResponseDeadlineUtc,
                x.ResolvedAtUtc.HasValue ? DateTime.MaxValue : x.ResolutionDeadlineUtc
            }.Min())
            .Select(sla =>
            {
                var incident = sla.Incident;
                var responseIsBreached = responseBreached(sla);
                var resolutionIsBreached = resolutionBreached(sla);
                var isAtRisk = atRisk(sla);
                users.TryGetValue(incident.AssignedToUserId ?? string.Empty, out var assigneeName);
                var responseTime = sla.RespondedAtUtc.HasValue
                    ? Math.Max(0, (sla.RespondedAtUtc.Value - incident.CreatedAtUtc).TotalMinutes)
                    : (double?)null;

                return new
                {
                    incidentId = incident.Id,
                    incident.TicketNumber,
                    incident.Title,
                    priority = (int)incident.Priority,
                    status = (int)incident.Status,
                    incident.TeamId,
                    teamName = incident.Team?.Name,
                    assignedToDisplayName = assigneeName,
                    responseDeadlineUtc = sla.ResponseDeadlineUtc,
                    resolutionDeadlineUtc = sla.ResolutionDeadlineUtc,
                    respondedAtUtc = sla.RespondedAtUtc,
                    resolvedAtUtc = sla.ResolvedAtUtc ?? incident.ResolvedAtUtc,
                    responseBreached = responseIsBreached,
                    resolutionBreached = resolutionIsBreached,
                    responseMinutes = responseTime,
                    escalationTier = responseIsBreached || resolutionIsBreached
                        ? $"Tier 2 · {incident.Team?.Name ?? "Support lead"}"
                        : isAtRisk
                            ? "Warning sent · 75%"
                            : $"Tier 1 · {incident.Team?.Name ?? assigneeName ?? "Unassigned"}"
                };
            })
            .ToList();

        return Ok(new
        {
            generatedAtUtc = now,
            metrics = new
            {
                responseSlaMet = evaluatedResponses.Count == 0 ? (double?)null : Math.Round(responseMetCount * 100d / evaluatedResponses.Count, 1),
                responseEvaluated = evaluatedResponses.Count,
                resolutionSlaMet = evaluatedResolutions.Count == 0 ? (double?)null : Math.Round(resolutionMetCount * 100d / evaluatedResolutions.Count, 1),
                resolutionEvaluated = evaluatedResolutions.Count,
                atRisk = activeSlas.Count(atRisk),
                activeBreaches = breachedActiveIds.Count,
                responseBreaches = activeSlas.Count(responseBreached),
                resolutionBreaches = activeSlas.Count(resolutionBreached)
            },
            incidents = activeRows
        });
    }

    [HttpGet("breaches")]
    public async Task<IActionResult> Breaches()
    {
        var incidentIds = _access.ApplyReadScope(User, _db.Incidents.AsNoTracking()).Select(x => x.Id);
        return Ok(await _db.IncidentSlas.AsNoTracking()
            .Where(x => incidentIds.Contains(x.IncidentId) &&
                (x.ResponseBreached || x.ResolutionBreached || (x.RespondedAtUtc == null && x.ResponseDeadlineUtc < DateTime.UtcNow) || (x.ResolvedAtUtc == null && x.ResolutionDeadlineUtc < DateTime.UtcNow)))
            .OrderBy(x => x.ResolutionDeadlineUtc)
            // Requesters may read this, so internal fields of the incident stay out.
            .Select(x => new { x.IncidentId, x.Incident.TicketNumber, x.Incident.Title, x.Incident.Priority, x.Incident.Status,
                x.ResponseDeadlineUtc, x.ResolutionDeadlineUtc, x.RespondedAtUtc, x.ResolvedAtUtc, x.ResponseBreached, x.ResolutionBreached })
            .ToListAsync());
    }

    [HttpGet("/api/incidents/{id:guid}/sla")]
    public async Task<IActionResult> IncidentSla(Guid id)
    {
        var incident = await _db.Incidents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident)) return Forbid();
        return Ok(await _db.IncidentSlas.AsNoTracking().FirstOrDefaultAsync(x => x.IncidentId == id));
    }
}
