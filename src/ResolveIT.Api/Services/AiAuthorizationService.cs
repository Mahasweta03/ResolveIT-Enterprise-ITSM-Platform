using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>What one signed-in user may use in AI features.</summary>
public sealed record AiAccess(string UserId, string Role, IReadOnlyList<Guid> TeamIds, Guid? DepartmentId,
    IReadOnlyList<KnowledgeAccessLevel> DocumentLevels, IncidentScope? Incidents, IReadOnlyList<string> ProblemLevels, bool WorkNotes, bool InvestigationNotes);

/// <summary>A record whose text was given to the model. For work notes, SourceId is the incident.</summary>
public sealed record AiSourceRef(AiSourceType Type, Guid SourceId);

/// <summary>
/// The one place that decides what AI features may use for a user. Everything comes from the signed-in identity and
/// SQL Server, never from the request. <see cref="GetAccessAsync"/> narrows the vector search. The Readable methods are the
/// real check: all text must be loaded through them.
/// </summary>
public sealed class AiAuthorizationService(ResolveItDbContext db, KnowledgeAccessService documents, IncidentAccessService incidents,
    IOptions<RedactionOptions> redaction)
{
    /// <summary>Name of the question feature in Redaction:WorkNoteFeatures.</summary>
    public const string AskFeature = "Ask";
    public const string InvestigationFeature = "Investigation";

    /// <summary>Returns null when the user may not use AI features.</summary>
    public async Task<AiAccess?> GetAccessAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        // The session check rejects tokens issued before a role change, so the role in the token is current.
        var role = IncidentAccessService.IsAdministrator(user) ? ApplicationRoles.Admin
            : new[] { ApplicationRoles.IncidentManager, ApplicationRoles.SupportEngineer, ApplicationRoles.Requester }.FirstOrDefault(user.IsInRole);
        var account = await db.Users.AsNoTracking().Where(item => item.Id == userId && item.IsActive)
            .Select(item => new { item.Id, item.TeamId, item.DepartmentId }).FirstOrDefaultAsync(cancellationToken);
        if (account is null || role is null) return null;

        // Two conditions: the user is staff, and the company allows work notes in this feature.
        var workNotes = AllowsWorkNotes(AskFeature);
        var investigationNotes = AllowsWorkNotes(InvestigationFeature);
        bool AllowsWorkNotes(string feature) => role != ApplicationRoles.Requester &&
            redaction.Value.WorkNoteFeatures.Contains(feature, StringComparer.OrdinalIgnoreCase);
        string[] allProblems = [AiRecordRules.LevelOf(ProblemSharing.AllStaff), AiRecordRules.LevelOf(ProblemSharing.ManagersOnly)];
        if (role == ApplicationRoles.Admin)
            return new(account.Id, role, [], null, Enum.GetValues<KnowledgeAccessLevel>(), new IncidentScope(All: true), allProblems, workNotes, investigationNotes);
        if (role == ApplicationRoles.Requester)
            return new(account.Id, role, [], account.DepartmentId, [KnowledgeAccessLevel.AllEmployees], null, [], false, false);

        var isManager = role == ApplicationRoles.IncidentManager;
        var teamIds = isManager
            ? await db.Teams.Where(team => team.TeamLeadUserId == account.Id).Select(team => team.Id).ToListAsync(cancellationToken)
            : await db.TeamMembers.Where(member => member.UserId == account.Id).Select(member => member.TeamId).ToListAsync(cancellationToken);
        if (!isManager && account.TeamId.HasValue && !teamIds.Contains(account.TeamId.Value)) teamIds.Add(account.TeamId.Value);
        var scope = new IncidentScope(TeamIds: teamIds, Unassigned: isManager);
        return new(account.Id, role, teamIds, account.DepartmentId, [KnowledgeAccessLevel.AllEmployees, KnowledgeAccessLevel.StaffOnly],
            scope, isManager ? allProblems : allProblems[..1], workNotes, investigationNotes);
    }

    /// <summary>Approved documents only, for administrators too.</summary>
    public IQueryable<KnowledgeDocument> ReadableDocuments(ClaimsPrincipal user) =>
        documents.ApplyReadScope(user, db.KnowledgeDocuments.AsNoTracking())
            .Where(document => document.ApprovalStatus == KnowledgeApprovalStatus.Approved);

    /// <summary>
    /// Employees can see their own tickets elsewhere in the app, but AI features never use tickets for them.
    /// Support engineers get their own teams' incidents only, even when another team's incident is assigned to them.
    /// </summary>
    public IQueryable<Incident> ReadableIncidents(ClaimsPrincipal user) => AnalyzableIncidents(user).Where(AiRecordRules.UsableIncident);

    /// <summary>Incidents of any status for analytics, with the same limits. Every count must start from this query.</summary>
    public IQueryable<Incident> AnalyzableIncidents(ClaimsPrincipal user)
    {
        var readable = incidents.ApplyReadScope(user, db.Incidents.AsNoTracking()).Where(_ => IsStaff(user));
        if (IncidentAccessService.IsOrganizationOperator(user)) return readable;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return readable.Where(incident => incident.TeamId != null &&
            (db.Users.Any(item => item.Id == userId && item.TeamId == incident.TeamId) ||
             db.TeamMembers.Any(member => member.UserId == userId && member.TeamId == incident.TeamId)));
    }

    /// <summary>Approved problems. Support engineers get those shared with all staff, which is how knowledge crosses teams.</summary>
    public IQueryable<ProblemRecord> ReadableProblems(ClaimsPrincipal user) =>
        db.ProblemRecords.AsNoTracking().Where(AiRecordRules.UsableProblem).Where(problem =>
            IncidentAccessService.IsOrganizationOperator(user) || (IsStaff(user) && problem.Sharing == ProblemSharing.AllStaff));

    /// <summary>Internal work notes, only of incidents the user may read.</summary>
    public IQueryable<IncidentComment> ReadableWorkNotes(ClaimsPrincipal user)
    {
        var readable = ReadableIncidents(user);
        return db.IncidentComments.AsNoTracking().Where(note => note.IsInternal && readable.Any(item => item.Id == note.IncidentId));
    }

    /// <summary>Internal work notes of one incident of any status, for staff who may open that incident.</summary>
    public IQueryable<IncidentComment> ReadableWorkNotesOf(ClaimsPrincipal user, Guid incidentId)
    {
        var readable = incidents.ApplyReadScope(user, db.Incidents.AsNoTracking()).Where(_ => IsStaff(user));
        return db.IncidentComments.AsNoTracking().Where(note => note.IsInternal && note.IncidentId == incidentId &&
            readable.Any(item => item.Id == incidentId));
    }

    /// <summary>
    /// Returns those of the given sources that the user may still use. Stored AI text repeats its sources, so it may only be shown
    /// when all of them are in the result.
    /// </summary>
    public async Task<HashSet<AiSourceRef>> ReadableSourcesAsync(ClaimsPrincipal user, AiAccess access, IEnumerable<AiSourceRef> sources,
        CancellationToken cancellationToken)
    {
        var readable = new HashSet<AiSourceRef>();
        foreach (var group in sources.Distinct().GroupBy(source => source.Type))
        {
            var allowed = group.Key switch
            {
                AiSourceType.Document => ReadableDocuments(user).Select(item => item.Id),
                AiSourceType.Incident => ReadableIncidents(user).Select(item => item.Id),
                AiSourceType.WorkNote when access.WorkNotes => ReadableIncidents(user).Select(item => item.Id),
                AiSourceType.Problem => ReadableProblems(user).Select(item => item.Id),
                _ => null
            };
            if (allowed is null) continue;
            foreach (var ids in group.Select(source => source.SourceId).Chunk(500))
                readable.UnionWith((await allowed.Where(id => ids.Contains(id)).ToListAsync(cancellationToken)).Select(id => new AiSourceRef(group.Key, id)));
        }
        return readable;
    }

    private static bool IsStaff(ClaimsPrincipal user) =>
        IncidentAccessService.IsOrganizationOperator(user) || user.IsInRole(ApplicationRoles.SupportEngineer);
}
