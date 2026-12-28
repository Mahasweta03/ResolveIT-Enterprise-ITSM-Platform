using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>Text the user is allowed to read. Score only orders the results of one search.</summary>
public sealed record AiEvidence(AiSourceType Type, Guid SourceId, string Title, string? Reference, Guid? ChunkId, int? PageNumber,
    string Text, double Score, bool IsDemoData = false);

/// <summary>WithheldNotes counts work notes that were left out because their redaction could not be trusted.</summary>
public sealed record AiRetrieval(IReadOnlyList<AiEvidence> Evidence, int WithheldNotes);

/// <summary>Finds evidence for a question. Throws <see cref="AiServiceException"/> when search is unavailable.</summary>
public sealed class AiRetrievalService(ResolveItDbContext db, AiAuthorizationService authorization, IAiServiceClient ai,
    RedactionService redaction, IAuditLogService audit, AiAuditContext auditContext)
{
    private const int MaxRecordText = 3000;
    private const int MaxIncidentsWithNotes = 5;
    private const int MaxNotesPerIncident = 10;

    public async Task<AiRetrieval> RetrieveAsync(ClaimsPrincipal user, AiAccess access, string query, int limit,
        bool includeTickets, bool includeWorkNotes, CancellationToken cancellationToken)
    {
        var hits = await ai.SearchIndexAsync(new VectorSearchRequest(query, limit,
            access.DocumentLevels.Select(level => level.ToString()).ToList(), access.DepartmentId,
            includeTickets ? access.Incidents : null, includeTickets ? access.ProblemLevels : null), cancellationToken);

        // The vector database's copy of the permissions can be out of date, so it only narrows the search.
        // SQL Server decides again here, and all text comes from SQL Server.
        var vectorIds = hits.Where(hit => hit.SourceType == "knowledge_document").Select(hit => hit.VectorId.ToString()).ToList();
        var chunks = await authorization.ReadableDocuments(user).SelectMany(document => document.Chunks)
            .Where(chunk => chunk.VectorId != null && vectorIds.Contains(chunk.VectorId))
            .Select(chunk => new { chunk.Id, chunk.VectorId, chunk.DocumentId, chunk.Document.Title, chunk.Document.FileName, chunk.ChunkText, chunk.PageNumber })
            .ToDictionaryAsync(chunk => chunk.VectorId!, cancellationToken);
        var incidentIds = Ids("incident");
        var incidents = incidentIds.Count == 0 || !includeTickets ? [] : await authorization.ReadableIncidents(user)
            .Where(incident => incidentIds.Contains(incident.Id)).ToDictionaryAsync(incident => incident.Id, cancellationToken);
        var problemIds = Ids("problem");
        var problems = problemIds.Count == 0 || !includeTickets ? [] : await authorization.ReadableProblems(user)
            .Where(problem => problemIds.Contains(problem.Id)).ToDictionaryAsync(problem => problem.Id, cancellationToken);

        var redactor = await redaction.GetRedactorAsync(cancellationToken);
        var evidence = new List<AiEvidence>();
        foreach (var hit in hits)
        {
            if (hit.SourceType == "knowledge_document" && chunks.Remove(hit.VectorId.ToString(), out var chunk))
                evidence.Add(new(AiSourceType.Document, chunk.DocumentId, chunk.Title, chunk.FileName, chunk.Id, chunk.PageNumber, chunk.ChunkText, hit.Score));
            // A long ticket can have several hits. Remove() makes sure it is used once.
            else if (hit.SourceType == "incident" && incidents.Remove(hit.DocumentId, out var incident))
            {
                var text = AiRecordRules.TextOf(incident, redactor);
                evidence.Add(new(AiSourceType.Incident, incident.Id, text.Title, incident.TicketNumber, null, null, Cut(text.Text), hit.Score, incident.IsDemoData));
            }
            else if (hit.SourceType == "problem" && problems.Remove(hit.DocumentId, out var problem))
            {
                var text = AiRecordRules.TextOf(problem, redactor);
                evidence.Add(new(AiSourceType.Problem, problem.Id, text.Title, null, null, null, Cut(text.Text), hit.Score));
            }
        }
        var withheld = includeTickets && includeWorkNotes && access.WorkNotes
            ? await AddWorkNotesAsync(user, access, redactor, evidence, cancellationToken) : 0;
        auditContext.AddSources(evidence.Select(item => new AiSourceRef(item.Type, item.SourceId)));
        return new(evidence, withheld);

        List<Guid> Ids(string type) => hits.Where(hit => hit.SourceType == type).Select(hit => hit.DocumentId).Distinct().ToList();
    }

    /// <summary>
    /// Adds the work notes of the incidents found. The caller has checked the role and the feature.
    /// </summary>
    private async Task<int> AddWorkNotesAsync(ClaimsPrincipal user, AiAccess access, TextRedactor redactor, List<AiEvidence> evidence,
        CancellationToken cancellationToken)
    {
        var incidents = evidence.Where(item => item.Type == AiSourceType.Incident).Take(MaxIncidentsWithNotes).ToList();
        var ids = incidents.Select(item => item.SourceId).ToList();
        if (ids.Count == 0) return 0;
        var notes = (await authorization.ReadableWorkNotes(user).Where(note => ids.Contains(note.IncidentId))
            .OrderByDescending(note => note.CreatedAtUtc).Select(note => new { note.IncidentId, note.Body }).ToListAsync(cancellationToken))
            .ToLookup(note => note.IncidentId, note => note.Body);
        var withheld = 0;
        foreach (var incident in incidents.Where(item => notes.Contains(item.SourceId)))
        {
            var (text, left) = RedactNotes(access, redactor, incident.SourceId, notes[incident.SourceId], "Work notes used in AI answer");
            withheld += left;
            if (text is not null)
                evidence.Add(new(AiSourceType.WorkNote, incident.SourceId, $"Work notes of {incident.Reference}", incident.Reference,
                    null, null, text, incident.Score, incident.IsDemoData));
        }
        // Saved before anything is sent. If the audit entry cannot be written, no note leaves.
        await db.SaveChangesAsync(cancellationToken);
        return withheld;
    }

    /// <summary>
    /// Redacts each note alone and leaves out those that cannot be trusted. Adds an audit entry, which the caller must save
    /// before it sends the text.
    /// </summary>
    public (string? Text, int Withheld) RedactNotes(AiAccess access, TextRedactor redactor, Guid incidentId, IEnumerable<string> newestFirst, string action)
    {
        var results = newestFirst.Take(MaxNotesPerIncident).Select(body => redactor.Redact(body.Trim(), strict: true)).ToList();
        audit.Record(access.UserId, action, "Incident", incidentId.ToString(),
            $"Notes: {results.Count}; {RedactionService.Describe(results)}; policy: {redactor.PolicyVersion}", DateTime.UtcNow);
        var trusted = results.Where(result => result.IsTrusted && result.Text.Length > 0).Select(result => $"- {result.Text}").ToList();
        return (trusted.Count > 0 ? Cut(string.Join('\n', trusted)) : null, results.Count(result => !result.IsTrusted));
    }

    public static string Cut(string text) => text.Length <= MaxRecordText ? text : text[..MaxRecordText];
}
