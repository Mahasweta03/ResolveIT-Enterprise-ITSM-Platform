using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Api.Services;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/incidents")]
[Authorize]
public class IncidentsController : ControllerBase
{
    private readonly ResolveItDbContext _db;
    private readonly IncidentAccessService _access;
    private readonly IIncidentWorkflowService _workflow;
    private readonly IIncidentAssignmentService _assignments;
    private readonly IIncidentNotificationService _notifications;
    private readonly IAuditLogService _audit;
    public IncidentsController(ResolveItDbContext db, IncidentAccessService access,
        IIncidentWorkflowService workflow, IIncidentAssignmentService assignments, IIncidentNotificationService notifications,
        IAuditLogService audit)
    { _db = db; _access = access; _workflow = workflow; _assignments = assignments; _notifications = notifications; _audit = audit; }

    [HttpGet]
    public async Task<ActionResult<PagedResult<IncidentListItem>>> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = "active", [FromQuery] IncidentPriority? priority = null, [FromQuery] string? search = null,
        [FromQuery] Guid? teamId = null, [FromQuery] string? slaState = null, [FromQuery] string? sort = "slaDeadline")
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = _access.ApplyReadScope(User, _db.Incidents.AsNoTracking())
            .Include(x => x.Sla).Include(x => x.Team).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(status, "active", StringComparison.OrdinalIgnoreCase))
                query = query.Where(x => x.Status != IncidentStatus.Resolved && x.Status != IncidentStatus.Closed);
            else if (Enum.TryParse<IncidentStatus>(status, true, out var parsedStatus))
                query = query.Where(x => x.Status == parsedStatus);
            else if (int.TryParse(status, out var statusValue) && Enum.IsDefined(typeof(IncidentStatus), statusValue))
                query = query.Where(x => x.Status == (IncidentStatus)statusValue);
            else
                return BadRequest(new { message = "Unknown incident status filter." });
        }
        if (priority.HasValue) query = query.Where(x => x.Priority == priority);
        if (teamId.HasValue) query = query.Where(x => x.TeamId == teamId.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchTerm = search.Trim();
            var matchingUserIds = await _db.Users.AsNoTracking()
                .Where(x => x.DisplayName.Contains(searchTerm) || (x.Email != null && x.Email.Contains(searchTerm)))
                .Select(x => x.Id)
                .ToListAsync();
            query = query.Where(x => x.Title.Contains(searchTerm) || x.TicketNumber.Contains(searchTerm) ||
                                     x.Category.Contains(searchTerm) ||
                                     (x.AssignedToUserId != null && matchingUserIds.Contains(x.AssignedToUserId)));
        }
        if (!string.IsNullOrWhiteSpace(slaState))
        {
            var now = DateTime.UtcNow;
            var state = slaState.ToLowerInvariant();
            query = state switch
            {
                "breached" => query.Where(x => x.Sla != null &&
                    (x.Sla.ResponseBreached || x.Sla.ResolutionBreached ||
                     (x.Sla.RespondedAtUtc == null && x.Sla.ResponseDeadlineUtc < now) ||
                     (x.Sla.ResolvedAtUtc == null && x.Sla.ResolutionDeadlineUtc < now))),
                "atRisk" or "atrisk" => query.Where(x => x.Sla != null &&
                    !x.Sla.ResponseBreached && !x.Sla.ResolutionBreached &&
                    ((x.Sla.RespondedAtUtc == null && x.Sla.ResponseDeadlineUtc >= now && x.Sla.ResponseDeadlineUtc <= now.AddMinutes(30)) ||
                     (x.Sla.ResolvedAtUtc == null && x.Sla.ResolutionDeadlineUtc >= now && x.Sla.ResolutionDeadlineUtc <= now.AddMinutes(30)))),
                "onTrack" or "ontrack" => query.Where(x => x.Sla != null &&
                    !x.Sla.ResponseBreached && !x.Sla.ResolutionBreached &&
                    !(x.Sla.RespondedAtUtc == null && x.Sla.ResponseDeadlineUtc < now) &&
                    !(x.Sla.ResolvedAtUtc == null && x.Sla.ResolutionDeadlineUtc < now) &&
                    (x.Sla.RespondedAtUtc != null || x.Sla.ResponseDeadlineUtc > now.AddMinutes(30)) &&
                    (x.Sla.ResolvedAtUtc != null || x.Sla.ResolutionDeadlineUtc > now.AddMinutes(30))),
                _ => query
            };
            if (state is not ("breached" or "atrisk" or "ontrack" or "atRisk"))
                return BadRequest(new { message = "Unknown SLA state filter." });
        }
        var total = await query.CountAsync();
        query = sort?.ToLowerInvariant() switch
        {
            "priority" => query.OrderBy(x => x.Priority).ThenBy(x => x.CreatedAtUtc),
            "newest" => query.OrderByDescending(x => x.CreatedAtUtc),
            "oldest" => query.OrderBy(x => x.CreatedAtUtc),
            "sla" or "sladeadline" => query.OrderBy(x => x.Sla == null).ThenBy(x => x.Sla!.ResolutionDeadlineUtc),
            _ => query.OrderBy(x => x.Sla == null).ThenBy(x => x.Sla!.ResolutionDeadlineUtc)
        };
        var incidents = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var assignedUserIds = incidents.Where(x => x.AssignedToUserId != null).Select(x => x.AssignedToUserId!).Distinct().ToList();
        var assignedUsers = await _db.Users.AsNoTracking().Where(x => assignedUserIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName);
        var nowUtc = DateTime.UtcNow;
        var items = incidents.Select(x => new IncidentListItem(x.Id, x.TicketNumber, x.Title, x.Category, x.Priority, x.Status,
            x.CreatedByUserId, x.AssignedToUserId, x.TeamId, x.CreatedAtUtc, x.UpdatedAtUtc,
            x.AssignedToUserId is not null && assignedUsers.TryGetValue(x.AssignedToUserId, out var displayName) ? displayName : null,
            x.Team?.Name, x.Sla?.ResolutionDeadlineUtc,
            x.ResolvedAtUtc,
            x.Sla is null ? null : Math.Round((x.Sla.ResolutionDeadlineUtc - nowUtc).TotalMinutes),
            x.Sla is not null && (x.Sla.ResponseBreached || x.Sla.ResolutionBreached ||
                (x.Sla.RespondedAtUtc is null && x.Sla.ResponseDeadlineUtc < nowUtc) ||
                (x.Sla.ResolvedAtUtc is null && x.Sla.ResolutionDeadlineUtc < nowUtc)))).ToList();
        return Ok(new PagedResult<IncidentListItem>(items, total, page, pageSize));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var incident = await _db.Incidents.AsNoTracking().Include(x => x.Sla).Include(x => x.Team).Include(x => x.Comments).Include(x => x.History)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident)) return Forbid();
        var includeInternal = IncidentAccessService.IsOrganizationOperator(User) || User.IsInRole(ApplicationRoles.SupportEngineer);
        var assignedToDisplayName = incident.AssignedToUserId is null ? null : await _db.Users.AsNoTracking()
            .Where(user => user.Id == incident.AssignedToUserId).Select(user => user.DisplayName).FirstOrDefaultAsync();
        var nowUtc = DateTime.UtcNow;
        return Ok(new IncidentDetailsItem(incident.Id, incident.TicketNumber, incident.Title, incident.Description, incident.Category,
            incident.Priority, incident.Status, incident.CreatedByUserId, incident.AssignedToUserId, incident.TeamId,
            incident.CreatedAtUtc, incident.UpdatedAtUtc, incident.ResolvedAtUtc,
            incident.Sla is null ? null : new IncidentSlaSummary(incident.Sla.ResponseDeadlineUtc, incident.Sla.ResolutionDeadlineUtc,
                incident.Sla.ResponseBreached, incident.Sla.ResolutionBreached),
            incident.Comments.Where(x => includeInternal || !x.IsInternal).Select(x => new IncidentCommentItem(x.Id, x.AuthorUserId, x.Body, x.IsInternal, x.CreatedAtUtc)).ToList(),
            incident.History.Select(x => new IncidentHistoryItem(x.Id, x.ActorUserId, x.Action, x.Details, x.CreatedAtUtc, x.OldValue, x.NewValue)).ToList(),
            assignedToDisplayName, incident.Team?.Name,
            incident.Sla is null ? null : Math.Round((incident.Sla.ResolutionDeadlineUtc - nowUtc).TotalMinutes),
            incident.Sla is not null && (incident.Sla.ResponseBreached || incident.Sla.ResolutionBreached ||
                (incident.Sla.RespondedAtUtc is null && incident.Sla.ResponseDeadlineUtc < nowUtc) ||
                (incident.Sla.ResolvedAtUtc is null && incident.Sla.ResolutionDeadlineUtc < nowUtc)),
            incident.ResolutionSummary,
            // Technical details are for staff, like the internal work notes.
            includeInternal ? incident.Application : null, includeInternal ? incident.ErrorMessage : null,
            includeInternal ? incident.RootCause : null, includeInternal ? incident.TroubleshootingSteps : null, incident.IsDemoData));
    }

    [HttpPost]
    [Authorize(Roles = ApplicationRoles.Admin + "," + ApplicationRoles.LegacyAdmin + "," + ApplicationRoles.IncidentManager + "," + ApplicationRoles.SupportEngineer + "," + ApplicationRoles.Requester)]
    public async Task<IActionResult> Create(CreateIncidentRequest request)
    {
        if (!Enum.IsDefined(request.Priority)) return BadRequest(new { message = "Unknown incident priority." });
        var isLimitedCreator = User.IsInRole(ApplicationRoles.Requester) || User.IsInRole(ApplicationRoles.SupportEngineer);
        var isSupportEngineer = User.IsInRole(ApplicationRoles.SupportEngineer);
        var createRequest = request with
        {
            Priority = isSupportEngineer ? IncidentPriority.P3Medium : request.Priority,
            TeamId = isLimitedCreator ? null : request.TeamId
        };
        try
        {
            var incident = await _workflow.CreateAsync(createRequest, User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var sla = incident.Sla!;
            return CreatedAtAction(nameof(GetById), new { id = incident.Id }, new IncidentDetailsItem(
                incident.Id, incident.TicketNumber, incident.Title, incident.Description, incident.Category, incident.Priority,
                incident.Status, incident.CreatedByUserId, incident.AssignedToUserId, incident.TeamId, incident.CreatedAtUtc,
                incident.UpdatedAtUtc, incident.ResolvedAtUtc,
                new IncidentSlaSummary(sla.ResponseDeadlineUtc, sla.ResolutionDeadlineUtc,
                    sla.ResponseBreached, sla.ResolutionBreached),
                Array.Empty<IncidentCommentItem>(),
                new[] { new IncidentHistoryItem(incident.History.First().Id, incident.History.First().ActorUserId,
                    incident.History.First().Action, incident.History.First().Details, incident.History.First().CreatedAtUtc) }));
        }
        catch (InvalidOperationException error)
        {
            return BadRequest(new { message = error.Message });
        }
    }

    [HttpGet("{id:guid}/attachments")]
    public async Task<IActionResult> Attachments(Guid id)
    {
        var incident = await _db.Incidents.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident)) return Forbid();
        var attachments = await _db.IncidentAttachments.AsNoTracking().Where(item => item.IncidentId == id)
            .OrderBy(item => item.CreatedAtUtc)
            .Select(item => new { item.Id, item.FileName, item.ContentType, item.FileSize, item.CreatedAtUtc })
            .ToListAsync();
        return Ok(attachments);
    }

    [HttpPost("{id:guid}/attachments")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> UploadAttachments(Guid id, [FromForm] List<IFormFile> files)
    {
        var incident = await _db.Incidents.FirstOrDefaultAsync(item => item.Id == id);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident)) return Forbid();
        if (files.Count == 0 || files.Count > 5)
            return BadRequest(new { message = "Choose between one and five files." });

        var allowedTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg",
            [".pdf"] = "application/pdf", [".txt"] = "text/plain", [".log"] = "text/plain"
        };
        if (files.Any(file => file.Length == 0 || file.Length > 10 * 1024 * 1024 ||
                              !allowedTypes.ContainsKey(Path.GetExtension(file.FileName))))
            return BadRequest(new { message = "Each attachment must be a PNG, JPG, PDF, TXT, or LOG file up to 10 MB." });
        if (files.Sum(file => file.Length) > 20 * 1024 * 1024)
            return BadRequest(new { message = "The combined attachment size cannot exceed 20 MB." });

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var attachments = new List<IncidentAttachment>();
        foreach (var file in files)
        {
            await using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer);
            attachments.Add(new IncidentAttachment
            {
                IncidentId = id,
                FileName = Path.GetFileName(file.FileName),
                ContentType = allowedTypes[Path.GetExtension(file.FileName)],
                FileSize = file.Length,
                UploadedByUserId = userId,
                Content = buffer.ToArray()
            });
        }
        _db.IncidentAttachments.AddRange(attachments);
        await _db.SaveChangesAsync();
        return Ok(attachments.Select(item => new { item.Id, item.FileName, item.ContentType, item.FileSize, item.CreatedAtUtc }));
    }

    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> DownloadAttachment(Guid id, Guid attachmentId)
    {
        var incident = await _db.Incidents.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident)) return Forbid();
        var attachment = await _db.IncidentAttachments.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == attachmentId && item.IncidentId == id);
        return attachment is null ? NotFound() : File(attachment.Content, attachment.ContentType, attachment.FileName);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = ApplicationRoles.AdminOrManager + "," + ApplicationRoles.Requester)]
    public async Task<IActionResult> Update(Guid id, UpdateIncidentRequest request)
    {
        var incident = await _db.Incidents.Include(x => x.Sla).FirstOrDefaultAsync(x => x.Id == id);
        if (incident is null) return NotFound();
        var isOperator = IncidentAccessService.IsOrganizationOperator(User);
        if (User.IsInRole(ApplicationRoles.IncidentManager) && !await _access.CanReadAsync(User, incident)) return Forbid();
        if (User.IsInRole(ApplicationRoles.Requester))
        {
            if (incident.CreatedByUserId != User.FindFirstValue(ClaimTypes.NameIdentifier) || incident.Status != IncidentStatus.New) return Forbid();
            incident.Title = request.Title.Trim(); incident.Description = request.Description.Trim();
            incident.UpdatedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return Ok(ToListItem(incident));
        }
        else
        {
            if (!isOperator && !await _access.CanWorkAsync(User, incident)) return Forbid();
            incident.Title = request.Title.Trim(); incident.Description = request.Description.Trim();
            if (isOperator && incident.Priority != request.Priority)
            {
                var oldPriority = incident.Priority;
                var priorityError = await SetPriorityAsync(incident, request.Priority);
                if (priorityError is not null) return priorityError;
                _db.IncidentHistory.Add(new IncidentHistory { IncidentId = id, ActorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!, Action = "Priority changed", OldValue = oldPriority.ToString(), NewValue = request.Priority.ToString(), Details = request.Priority.ToString() });
            }
        }
        var category = await _db.IncidentCategories.FirstOrDefaultAsync(item => item.IsActive && item.CategoryName == request.Category.Trim());
        if (category is null) return BadRequest(new { message = "The selected incident category does not exist or is inactive." });
        if (incident.CategoryId != category.CategoryId)
        {
            var oldCategory = incident.Category;
            incident.CategoryId = category.CategoryId;
            incident.Category = category.CategoryName;
            _db.IncidentHistory.Add(new IncidentHistory
            {
                IncidentId = id,
                ActorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!,
                Action = "Category changed",
                OldValue = oldCategory,
                NewValue = category.CategoryName,
                Details = $"Category changed from {oldCategory} to {category.CategoryName}"
            });
        }
        incident.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(); return Ok(ToListItem(incident));
    }

    [HttpPatch("{id:guid}/assign")]
    [Authorize(Roles = ApplicationRoles.AdminOrManager)]
    public async Task<IActionResult> Assign(Guid id, AssignIncidentRequest request, CancellationToken cancellationToken)
    {
        var assignedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var existingIncident = await _db.Incidents.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (existingIncident is null) return NotFound();
        if (!await _access.CanReadAsync(User, existingIncident, cancellationToken)) return Forbid();
        if (User.IsInRole(ApplicationRoles.IncidentManager) && request.TeamId.HasValue &&
            !await _access.CanAccessTeamAsync(User, request.TeamId.Value, cancellationToken)) return Forbid();
        try
        {
            await _assignments.AssignAsync(id,
                new IncidentAssignmentRequest(request.EngineerUserId, assignedByUserId, request.TeamId, request.AssignmentInstructions),
                assignedByUserId, cancellationToken);
            var incident = await _db.Incidents.FirstAsync(item => item.Id == id, cancellationToken);
            return Ok(ToListItem(incident));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException error)
        {
            return BadRequest(new { message = error.Message });
        }
    }

    [HttpPost("{id:guid}/claim")]
    [Authorize(Roles = ApplicationRoles.SupportEngineer)]
    public async Task<IActionResult> Claim(Guid id, CancellationToken cancellationToken)
    {
        var incident = await _db.Incidents.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null) return NotFound();
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        if (!await _access.CanReadAsync(User, incident, cancellationToken)) return Forbid();
        if (incident.Status is IncidentStatus.Resolved or IncidentStatus.Closed)
            return Conflict(new { message = "Only active incidents can be claimed." });
        if (incident.AssignedToUserId is not null)
            return Conflict(new { message = "This incident has already been claimed." });
        if (!incident.TeamId.HasValue)
            return Conflict(new { message = "This incident is not assigned to a team you can claim from." });
        try
        {
            await _assignments.AssignAsync(id,
                new IncidentAssignmentRequest(userId, userId, incident.TeamId), userId, cancellationToken);
            return Ok(ToListItem(await _db.Incidents.FirstAsync(item => item.Id == id, cancellationToken)));
        }
        catch (InvalidOperationException error)
        {
            return BadRequest(new { message = error.Message });
        }
    }

    [HttpGet("{id:guid}/assignments/current")]
    [Authorize]
    public async Task<IActionResult> CurrentAssignment(Guid id)
    {
        var incident = await _db.Incidents.FirstOrDefaultAsync(incident => incident.Id == id);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident)) return Forbid();
        var assignment = await _db.IncidentAssignments.AsNoTracking()
            .Include(item => item.AssignedTo).Include(item => item.AssignedBy).Include(item => item.Team)
            .FirstOrDefaultAsync(item => item.IncidentId == id && item.IsCurrent);
        return assignment is null ? Ok(null) : Ok(ToAssignmentItem(assignment, CanViewAssignmentInstructions()));
    }

    [HttpGet("{id:guid}/assignments")]
    [Authorize]
    public async Task<IActionResult> AssignmentHistory(Guid id)
    {
        var incident = await _db.Incidents.FirstOrDefaultAsync(incident => incident.Id == id);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident)) return Forbid();
        var history = await _db.IncidentAssignments.AsNoTracking()
            .Include(item => item.AssignedTo).Include(item => item.AssignedBy).Include(item => item.Team)
            .Where(item => item.IncidentId == id).OrderByDescending(item => item.AssignedAtUtc).ToListAsync();
        return Ok(history.Select(item => ToAssignmentItem(item, CanViewAssignmentInstructions())));
    }

    [HttpPatch("assign-team")]
    [Authorize(Roles = ApplicationRoles.AdminOrManager)]
    public async Task<IActionResult> AssignTeam(BulkAssignTeamRequest request, CancellationToken cancellationToken)
    {
        var incidentIds = request.IncidentIds.Distinct().ToArray();
        if (incidentIds.Length == 0)
            return BadRequest(new { message = "Select at least one incident to assign." });

        var team = await _db.Teams.FirstOrDefaultAsync(x => x.Id == request.TeamId && x.IsActive, cancellationToken);
        if (team is null)
            return BadRequest(new { message = "The selected team does not exist or is inactive." });
        if (User.IsInRole(ApplicationRoles.IncidentManager) &&
            !await _access.CanAccessTeamAsync(User, team.Id, cancellationToken)) return Forbid();

        var incidents = await _db.Incidents.Where(x => incidentIds.Contains(x.Id)).ToListAsync(cancellationToken);
        if (incidents.Count != incidentIds.Length)
            return NotFound(new { message = "One or more selected incidents could not be found." });
        foreach (var incident in incidents)
            if (!await _access.CanReadAsync(User, incident, cancellationToken)) return Forbid();

        var actorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var now = DateTime.UtcNow;
        foreach (var incident in incidents)
        {
            var oldTeamId = incident.TeamId;
            incident.TeamId = team.Id;
            if (incident.Status == IncidentStatus.New)
                incident.Status = IncidentStatus.Assigned;
            incident.UpdatedAtUtc = now;
            var teamHistory = new IncidentHistory
            {
                IncidentId = incident.Id,
                ActorUserId = actorUserId,
                Action = "Team assigned",
                Details = team.Name,
                OldValue = oldTeamId?.ToString(),
                NewValue = team.Id.ToString(),
                CreatedAtUtc = now
            };
            _db.IncidentHistory.Add(teamHistory);
            _audit.Record(actorUserId, "Incident team changed", "Incident", incident.Id.ToString(),
                $"From: {oldTeamId?.ToString() ?? "none"}; to: {team.Id}", now);
            if (oldTeamId != team.Id)
                await _notifications.AddAsync(
                    await _notifications.GetTeamUserIdsAsync(team.Id, cancellationToken),
                    $"incident:{incident.Id}:team-assignment:{teamHistory.Id}",
                    "Incident assigned to your team",
                    $"{incident.TicketNumber}: {incident.Title}",
                    $"/incidents/{incident.Id}", now, cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Ok(new { assignedCount = incidents.Count, teamId = team.Id, teamName = team.Name });
    }

    [HttpPatch("{id:guid}/priority")]
    [Authorize(Roles = ApplicationRoles.AdminOrManager)]
    public async Task<IActionResult> Priority(Guid id, [FromBody] IncidentPriority priority)
    {
        var incident = await _db.Incidents.Include(x => x.Sla).FirstOrDefaultAsync(x => x.Id == id);
        if (incident is null) return NotFound();
        if (User.IsInRole(ApplicationRoles.IncidentManager) && !await _access.CanReadAsync(User, incident)) return Forbid();
        if (!Enum.IsDefined(priority)) return BadRequest(new { message = "Unknown incident priority." });
        var oldPriority = incident.Priority;
        var priorityError = await SetPriorityAsync(incident, priority);
        if (priorityError is not null) return priorityError;
        _db.IncidentHistory.Add(new IncidentHistory { IncidentId = id, ActorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!, Action = "Priority changed", OldValue = oldPriority.ToString(), NewValue = priority.ToString(), Details = priority.ToString() });
        _audit.Record(User.FindFirstValue(ClaimTypes.NameIdentifier), "Incident priority changed", "Incident",
            incident.Id.ToString(), $"From: {oldPriority}; to: {priority}", DateTime.UtcNow);
        await _db.SaveChangesAsync(); return Ok(ToListItem(incident));
    }

    [HttpPatch("{id:guid}/status")]
    [Authorize(Roles = ApplicationRoles.Internal)]
    public async Task<IActionResult> Status(Guid id, StatusRequest request, CancellationToken cancellationToken)
    {
        var incident = await _db.Incidents.Include(x => x.Sla).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (incident is null) return NotFound();
        if (User.IsInRole(ApplicationRoles.IncidentManager) &&
            !await _access.CanReadAsync(User, incident, cancellationToken)) return Forbid();
        var isOperator = IncidentAccessService.IsOrganizationOperator(User);
        if (!isOperator && !await _access.CanWorkAsync(User, incident, cancellationToken)) return Forbid();
        if (request.Status == IncidentStatus.Resolved && !isOperator &&
            incident.AssignedToUserId != User.FindFirstValue(ClaimTypes.NameIdentifier)) return Forbid();
        if (request.Status == IncidentStatus.Closed && !isOperator) return Forbid();
        var resolutionSummary = request.ResolutionSummary?.Trim();
        if (request.Status == IncidentStatus.Resolved &&
            (string.IsNullOrWhiteSpace(resolutionSummary) || resolutionSummary.Length < 3))
            return BadRequest(new { message = "A resolution summary of at least 3 characters is required." });
        var valid = (incident.Status, request.Status) switch
        {
            (IncidentStatus.New, IncidentStatus.Assigned) => true,
            (IncidentStatus.Assigned, IncidentStatus.InProgress) => true,
            (IncidentStatus.Assigned, IncidentStatus.Pending) => true,
            (IncidentStatus.InProgress, IncidentStatus.Pending) => true,
            (IncidentStatus.Pending, IncidentStatus.InProgress) => true,
            (IncidentStatus.InProgress, IncidentStatus.Resolved) => true,
            (IncidentStatus.Resolved, IncidentStatus.Closed) => true,
            _ => false
        };
        if (!valid) return Conflict(new { message = $"Transition from {incident.Status} to {request.Status} is not allowed" });
        var previousStatus = incident.Status;
        var now = DateTime.UtcNow;
        incident.Status = request.Status; incident.UpdatedAtUtc = now;
        if (request.Status == IncidentStatus.Resolved)
        {
            incident.ResolvedAtUtc = now;
            incident.ResolutionSummary = resolutionSummary;
            if (incident.Sla is not null)
            {
                if (incident.Sla.RespondedAtUtc is null)
                {
                    incident.Sla.RespondedAtUtc = now;
                    incident.Sla.ResponseBreached = now > incident.Sla.ResponseDeadlineUtc;
                }
                incident.Sla.ResolvedAtUtc = incident.ResolvedAtUtc;
                incident.Sla.ResolutionBreached = incident.ResolvedAtUtc > incident.Sla.ResolutionDeadlineUtc;
            }
        }
        if (request.Status == IncidentStatus.Closed) incident.ClosedAtUtc = incident.UpdatedAtUtc;
        if ((request.Status is IncidentStatus.InProgress or IncidentStatus.Pending) && incident.Sla is not null && incident.Sla.RespondedAtUtc is null)
        {
            incident.Sla.RespondedAtUtc = now;
            incident.Sla.ResponseBreached = now > incident.Sla.ResponseDeadlineUtc;
        }
        var statusHistory = new IncidentHistory
        {
            IncidentId = incident.Id,
            ActorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            Action = "Status changed",
            Details = request.Status.ToString(),
            OldValue = previousStatus.ToString(),
            NewValue = request.Status.ToString(),
            CreatedAtUtc = now
        };
        _db.IncidentHistory.Add(statusHistory);
        _audit.Record(User.FindFirstValue(ClaimTypes.NameIdentifier), "Incident status changed", "Incident",
            incident.Id.ToString(), $"From: {previousStatus}; to: {request.Status}", now);
        if (request.Status == IncidentStatus.Resolved)
        {
            _db.IncidentHistory.Add(new IncidentHistory
            {
                IncidentId = incident.Id,
                ActorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!,
                Action = "Resolution summary",
                Details = resolutionSummary,
                CreatedAtUtc = now
            });
            var recipients = (await _notifications.GetManagerUserIdsAsync(cancellationToken))
                .Append(incident.CreatedByUserId);
            await _notifications.AddAsync(recipients, $"incident:{incident.Id}:resolved:{statusHistory.Id}",
                "Incident resolved", $"{incident.TicketNumber} has been resolved.", $"/incidents/{incident.Id}",
                now, cancellationToken);
        }
        else if (request.Status == IncidentStatus.InProgress)
            await _notifications.AddAsync([incident.CreatedByUserId],
                $"incident:{incident.Id}:started:{statusHistory.Id}", "Engineer started work",
                $"{incident.TicketNumber} is now in progress.", $"/incidents/{incident.Id}", now, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken); return Ok(ToListItem(incident));
    }

    [HttpPost("{id:guid}/comments")]
    public async Task<IActionResult> Comment(Guid id, CommentRequest request, CancellationToken cancellationToken)
    {
        var incident = await _db.Incidents.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident, cancellationToken)) return Forbid();
        if (request.IsInternal && (!IncidentAccessService.IsOrganizationOperator(User) && !User.IsInRole(ApplicationRoles.SupportEngineer))) return Forbid();
        var now = DateTime.UtcNow;
        var comment = new IncidentComment
        {
            IncidentId = id,
            AuthorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            Body = request.Body.Trim(),
            IsInternal = request.IsInternal,
            CreatedAtUtc = now
        };
        _db.IncidentComments.Add(comment);
        IncidentHistory? commentHistory = null;
        if (!comment.IsInternal)
        {
            commentHistory = new IncidentHistory
            {
                IncidentId = id,
                ActorUserId = comment.AuthorUserId,
                Action = "Public comment added",
                Details = "A public comment was added.",
                CreatedAtUtc = now
            };
            _db.IncidentHistory.Add(commentHistory);
            _audit.Record(comment.AuthorUserId, "Public comment added", "Incident", incident.Id.ToString(),
                "A public comment was added.", now);
            var recipients = new List<string> { incident.CreatedByUserId };
            if (!string.IsNullOrWhiteSpace(incident.AssignedToUserId))
                recipients.Add(incident.AssignedToUserId);
            else
                recipients.AddRange(await _notifications.GetTeamUserIdsAsync(incident.TeamId, cancellationToken));
            recipients.RemoveAll(userId => userId == comment.AuthorUserId);
            await _notifications.AddAsync(recipients,
                $"incident:{incident.Id}:public-comment:{commentHistory.Id}", "New public comment",
                $"{incident.TicketNumber} has a new comment.", $"/incidents/{incident.Id}", now, cancellationToken);
        }
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(new IncidentCommentItem(comment.Id, comment.AuthorUserId, comment.Body, comment.IsInternal, comment.CreatedAtUtc));
    }

    [HttpGet("{id:guid}/history")]
    public async Task<IActionResult> History(Guid id)
    {
        var incident = await _db.Incidents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (incident is null) return NotFound();
        if (!await _access.CanReadAsync(User, incident)) return Forbid();
        return Ok(await _db.IncidentHistory.AsNoTracking().Where(x => x.IncidentId == id).OrderByDescending(x => x.CreatedAtUtc).ToListAsync());
    }

    [HttpPost("{id:guid}/resolve")]
    [Authorize(Roles = ApplicationRoles.Internal)]
    public async Task<IActionResult> Resolve(Guid id, ResolveIncidentRequest request, CancellationToken cancellationToken)
    {
        var incident = await _db.Incidents.Include(x => x.Sla).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (incident is null) return NotFound();
        if (User.IsInRole(ApplicationRoles.IncidentManager) &&
            !await _access.CanReadAsync(User, incident, cancellationToken)) return Forbid();
        if (!IncidentAccessService.IsOrganizationOperator(User) && incident.AssignedToUserId != User.FindFirstValue(ClaimTypes.NameIdentifier)) return Forbid();
        if (incident.Status is not (IncidentStatus.Assigned or IncidentStatus.InProgress or IncidentStatus.Pending))
            return Conflict(new { message = "Only active incidents can be resolved." });
        var previousStatus = incident.Status;
        var resolvedAt = DateTime.UtcNow;
        var resolutionSummary = request.ResolutionSummary.Trim();
        if (string.IsNullOrWhiteSpace(resolutionSummary) || resolutionSummary.Length < 3)
            return BadRequest(new { message = "A resolution summary of at least 3 characters is required." });
        incident.Status = IncidentStatus.Resolved;
        incident.ResolvedAtUtc = resolvedAt;
        incident.UpdatedAtUtc = resolvedAt;
        incident.ResolutionSummary = resolutionSummary;
        // An empty field keeps what was recorded earlier.
        if (!string.IsNullOrWhiteSpace(request.Application)) incident.Application = request.Application.Trim();
        if (!string.IsNullOrWhiteSpace(request.ErrorMessage)) incident.ErrorMessage = request.ErrorMessage.Trim();
        if (!string.IsNullOrWhiteSpace(request.RootCause)) incident.RootCause = request.RootCause.Trim();
        if (!string.IsNullOrWhiteSpace(request.TroubleshootingSteps)) incident.TroubleshootingSteps = request.TroubleshootingSteps.Trim();
        if (incident.Sla is not null)
        {
            if (incident.Sla.RespondedAtUtc is null)
            {
                incident.Sla.RespondedAtUtc = resolvedAt;
                incident.Sla.ResponseBreached = resolvedAt > incident.Sla.ResponseDeadlineUtc;
            }
            incident.Sla.ResolvedAtUtc = resolvedAt;
            incident.Sla.ResolutionBreached = resolvedAt > incident.Sla.ResolutionDeadlineUtc;
        }
        var resolvedHistory = new IncidentHistory
        {
            IncidentId = incident.Id,
            ActorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            Action = "Status changed",
            Details = IncidentStatus.Resolved.ToString(),
            OldValue = previousStatus.ToString(),
            NewValue = IncidentStatus.Resolved.ToString(),
            CreatedAtUtc = resolvedAt
        };
        _db.IncidentHistory.Add(resolvedHistory);
        _audit.Record(User.FindFirstValue(ClaimTypes.NameIdentifier), "Incident resolved", "Incident",
            incident.Id.ToString(), $"From: {previousStatus}; to: {IncidentStatus.Resolved}", resolvedAt);
        _db.IncidentHistory.Add(new IncidentHistory
        {
            IncidentId = incident.Id,
            ActorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            Action = "Resolution summary",
            Details = resolutionSummary,
            CreatedAtUtc = resolvedAt
        });
        var recipients = (await _notifications.GetManagerUserIdsAsync(cancellationToken))
            .Append(incident.CreatedByUserId);
        await _notifications.AddAsync(recipients, $"incident:{incident.Id}:resolved:{resolvedHistory.Id}",
            "Incident resolved", $"{incident.TicketNumber} has been resolved.", $"/incidents/{incident.Id}",
            resolvedAt, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken); return Ok(ToListItem(incident));
    }

    [HttpPost("{id:guid}/reopen")]
    [Authorize(Roles = ApplicationRoles.AdminOrManager + "," + ApplicationRoles.SupportEngineer + "," + ApplicationRoles.Requester)]
    public async Task<IActionResult> Reopen(Guid id, CancellationToken cancellationToken)
    {
        var incident = await _db.Incidents.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null) return NotFound();
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isRequester = User.IsInRole(ApplicationRoles.Requester);
        if (User.IsInRole(ApplicationRoles.IncidentManager) &&
            !await _access.CanReadAsync(User, incident, cancellationToken)) return Forbid();
        if (isRequester)
        {
            if (incident.CreatedByUserId != userId) return Forbid();
        }
        else if (!IncidentAccessService.IsOrganizationOperator(User) && incident.AssignedToUserId != userId) return Forbid();
        if (incident.Status != IncidentStatus.Resolved) return Conflict(new { message = "Only resolved incidents can be reopened" });
        var previousStatus = incident.Status;
        var now = DateTime.UtcNow;
        var reopenedStatus = isRequester ? IncidentStatus.Reopened : IncidentStatus.InProgress;
        incident.Status = reopenedStatus;
        incident.ResolvedAtUtc = null;
        incident.ClosedAtUtc = null;
        incident.UpdatedAtUtc = now;
        incident.ResolutionSummary = null;
        if (isRequester)
        {
            incident.AssignedToUserId = null;
            var currentAssignments = await _db.IncidentAssignments
                .Where(item => item.IncidentId == id && item.IsCurrent)
                .ToListAsync(cancellationToken);
            foreach (var assignment in currentAssignments)
                assignment.IsCurrent = false;
        }
        var sla = await _db.IncidentSlas.FirstOrDefaultAsync(item => item.IncidentId == incident.Id, cancellationToken);
        if (sla is not null) { sla.ResolvedAtUtc = null; sla.ResolutionBreached = false; }
        var reopenedHistory = new IncidentHistory
        {
            IncidentId = incident.Id,
            ActorUserId = userId!,
            Action = "Reopened",
            Details = isRequester ? "Employee reopened the incident for further support." : "Incident reopened.",
            OldValue = previousStatus.ToString(),
            NewValue = reopenedStatus.ToString(),
            CreatedAtUtc = now
        };
        _db.IncidentHistory.Add(reopenedHistory);
        _audit.Record(userId, "Incident reopened", "Incident", incident.Id.ToString(),
            $"From: {previousStatus}; to: {reopenedStatus}", now);
        var reopenRecipients = (await _notifications.GetManagerUserIdsAsync(cancellationToken))
            .Concat(await _notifications.GetTeamUserIdsAsync(incident.TeamId, cancellationToken))
            .Append(incident.CreatedByUserId)
            .Where(recipientId => recipientId != userId);
        await _notifications.AddAsync(reopenRecipients, $"incident:{incident.Id}:reopened:{reopenedHistory.Id}",
            "Incident reopened", $"{incident.TicketNumber} was reopened and needs review.",
            $"/incidents/{incident.Id}", now, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(ToListItem(incident));
    }

    [HttpPost("{id:guid}/confirm-resolution")]
    [Authorize(Roles = ApplicationRoles.Requester)]
    public async Task<IActionResult> ConfirmResolution(Guid id, CancellationToken cancellationToken)
    {
        var incident = await _db.Incidents.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null) return NotFound();
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (incident.CreatedByUserId != userId) return Forbid();
        if (incident.Status != IncidentStatus.Resolved)
            return Conflict(new { message = "Only resolved incidents can be confirmed." });

        var now = DateTime.UtcNow;
        incident.Status = IncidentStatus.Closed;
        incident.ClosedAtUtc = now;
        incident.UpdatedAtUtc = now;
        var confirmationHistory = new IncidentHistory
        {
            IncidentId = incident.Id,
            ActorUserId = userId!,
            Action = "Resolution confirmed",
            Details = "Requester confirmed the issue is resolved.",
            OldValue = IncidentStatus.Resolved.ToString(),
            NewValue = IncidentStatus.Closed.ToString(),
            CreatedAtUtc = now
        };
        _db.IncidentHistory.Add(confirmationHistory);
        _audit.Record(userId, "Incident resolution confirmed", "Incident", incident.Id.ToString(),
            "Requester confirmed the incident resolution.", now);
        var recipients = !string.IsNullOrWhiteSpace(incident.AssignedToUserId)
            ? [incident.AssignedToUserId]
            : await _notifications.GetManagerUserIdsAsync(cancellationToken);
        await _notifications.AddAsync(recipients, $"incident:{incident.Id}:confirmed:{confirmationHistory.Id}",
            "Resolution confirmed", $"{incident.TicketNumber} was confirmed by the requester.",
            $"/incidents/{incident.Id}", now, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(ToListItem(incident));
    }

    private static IncidentListItem ToListItem(Incident incident) =>
        new(incident.Id, incident.TicketNumber, incident.Title, incident.Category, incident.Priority, incident.Status,
            incident.CreatedByUserId, incident.AssignedToUserId, incident.TeamId, incident.CreatedAtUtc, incident.UpdatedAtUtc,
            ResolvedAtUtc: incident.ResolvedAtUtc);

    private bool CanViewAssignmentInstructions() =>
        IncidentAccessService.IsOrganizationOperator(User) || User.IsInRole(ApplicationRoles.SupportEngineer);

    private static object ToAssignmentItem(IncidentAssignment assignment, bool includeInstructions) => new
    {
        assignment.AssignmentId,
        assignment.IncidentId,
        assignment.AssignedToUserId,
        assignedTo = assignment.AssignedTo?.DisplayName,
        assignment.AssignedByUserId,
        assignedBy = assignment.AssignedBy.DisplayName,
        assignment.TeamId,
        teamName = assignment.Team?.Name,
        assignmentInstructions = includeInstructions ? assignment.AssignmentInstructions : null,
        assignment.AssignedAtUtc,
        assignment.IsCurrent
    };

    private async Task<IActionResult?> SetPriorityAsync(Incident incident, IncidentPriority priority)
    {
        var policy = await _db.SlaPolicies.FirstOrDefaultAsync(item => item.Priority == priority && item.IsActive);
        if (policy is null) return BadRequest(new { message = "There is no active SLA policy for this priority." });
        incident.Priority = priority;
        incident.UpdatedAtUtc = DateTime.UtcNow;
        if (incident.Sla is not null)
        {
            incident.Sla.SlaPolicyId = policy.Id;
            if (incident.Sla.RespondedAtUtc is null)
                incident.Sla.ResponseDeadlineUtc = incident.UpdatedAtUtc.AddMinutes(policy.ResponseMinutes);
            if (incident.Sla.ResolvedAtUtc is null)
                incident.Sla.ResolutionDeadlineUtc = incident.UpdatedAtUtc.AddMinutes(policy.ResolutionMinutes);
        }
        return null;
    }
}
