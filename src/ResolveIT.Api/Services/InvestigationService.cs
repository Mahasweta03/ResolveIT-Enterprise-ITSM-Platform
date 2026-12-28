using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>
/// Writes and stores AI reports about an incident. It never changes the incident: it only reads it and adds report rows.
/// The caller has checked that the user is staff and may open the incident.
/// </summary>
public sealed class InvestigationService(ResolveItDbContext db, AiAuthorizationService authorization, AiRetrievalService retrieval,
    SimilarIncidentService similar, IAiServiceClient ai, RedactionService redaction, AiFeedbackService feedback, AiAuditContext auditContext, IAuditLogService audit, ILogger<InvestigationService> logger)
{
    private const int KnowledgeLimit = 15;
    private const int MaxIncidentText = 3900;
    private const string IncidentKey = "INC", NotesKey = "NOTES";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Returns null when the incident's text cannot be checked for sensitive data. Throws <see cref="AiServiceException"/> when unavailable.</summary>
    public async Task<InvestigationResponse?> CreateAsync(ClaimsPrincipal user, AiAccess access, Incident incident, CancellationToken cancellationToken)
    {
        var redactor = await redaction.GetRedactorAsync(cancellationToken);
        var query = SimilarIncidentService.BuildQuery(incident, redactor);
        if (query.Length == 0) return null;
        var limitations = new List<string>();

        // Past incidents come from their own search, which has the team limit. This search finds documents and approved problems.
        var found = (await similar.FindAsync(user, access, incident, cancellationToken)).Items.ToDictionary(item => item.Id);
        var knowledge = (await retrieval.RetrieveAsync(user, access with { Incidents = null }, query, KnowledgeLimit,
            includeTickets: true, includeWorkNotes: false, cancellationToken)).Evidence.Where(item => item.Type != AiSourceType.Incident);
        var ids = found.Keys.ToList();
        var past = await authorization.ReadableIncidents(user).Where(item => ids.Contains(item.Id)).ToListAsync(cancellationToken);
        var evidence = past.OrderByDescending(item => found[item.Id].RelevanceScore).Select(item =>
        {
            var text = AiRecordRules.TextOf(item, redactor);
            return new AiEvidence(AiSourceType.Incident, item.Id, text.Title, item.TicketNumber, null, null,
                AiRetrievalService.Cut(text.Text), found[item.Id].RelevanceScore, item.IsDemoData);
        }).Concat(knowledge).ToList();
        var byKey = evidence.Select((item, index) => (Key: $"S{index + 1}", item)).ToDictionary(pair => pair.Key, pair => pair.item);

        AnswerEvidence? notes = null;
        if (access.InvestigationNotes)
        {
            var bodies = await authorization.ReadableWorkNotesOf(user, incident.Id).OrderByDescending(note => note.CreatedAtUtc)
                .Select(note => note.Body).ToListAsync(cancellationToken);
            if (bodies.Count > 0)
            {
                var (text, withheld) = retrieval.RedactNotes(access, redactor, incident.Id, bodies, "Work notes used in AI investigation");
                if (text is not null) notes = new(NotesKey, "Work notes of this incident", text);
                if (withheld > 0) limitations.Add($"{withheld} work note(s) were left out because they may contain sensitive data.");
            }
        }
        else limitations.Add("Internal work notes were not used, because the settings do not allow it.");
        // Saved before anything is sent. If the audit entry cannot be written, no note leaves.
        await db.SaveChangesAsync(cancellationToken);

        var own = AiRecordRules.TextOf(incident, redactor);
        var ownText = own.Text.Length <= MaxIncidentText ? own.Text : own.Text[..MaxIncidentText];
        var result = await ai.InvestigateAsync(new(new(IncidentKey, own.Title, ownText), notes,
            byKey.Select(pair => new AnswerEvidence(pair.Key, pair.Value.Title, pair.Value.Text)).ToList()), cancellationToken);

        var sla = await db.IncidentSlas.AsNoTracking().FirstOrDefaultAsync(item => item.IncidentId == incident.Id, cancellationToken);
        var builder = new InvestigationReportBuilder(incident, own.Title, Safe(incident.Application), byKey, notes is not null, found, result);
        var report = builder.Build(limitations, sla, DateTime.UtcNow);
        var record = new AiInvestigation
        {
            IncidentId = incident.Id, RequestedByUserId = access.UserId, CreatedAtUtc = DateTime.UtcNow, IncidentUpdatedAtUtc = incident.UpdatedAtUtc,
            Model = result.Model, EvidenceStrength = report.Assessment.EvidenceStrength, Confidence = report.Assessment.Confidence.Level,
            ReportJson = JsonSerializer.Serialize(report, Json),
            // The similar incidents are in the report even when the model did not find them useful.
            Sources = byKey.Select(pair => new AiInvestigationSource
            {
                SourceType = pair.Value.Type, SourceId = pair.Value.SourceId, ChunkId = pair.Value.ChunkId, PageNumber = pair.Value.PageNumber,
                Number = builder.NumberOf(pair.Key), Title = pair.Value.Title.Length <= 500 ? pair.Value.Title : pair.Value.Title[..500]
            }).ToList()
        };
        db.AIInvestigations.Add(record);
        audit.Record(access.UserId, "AI investigation created", "Incident", incident.Id.ToString(),
            $"Report: {record.Id}; sources: {evidence.Count}; evidence: {record.EvidenceStrength}; statements removed: {result.RemovedStatements}", record.CreatedAtUtc);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("AI investigation {InvestigationId}: {Sources} sources, evidence {Strength}", record.Id, evidence.Count, record.EvidenceStrength);
        return await GetAsync(user, access, incident, cancellationToken, record.Id);

        string? Safe(string? text) => string.IsNullOrWhiteSpace(text) ? null : redactor.Redact(text) is { IsTrusted: true } safe ? safe.Text : "(withheld)";
    }

    /// <summary>Returns the newest report, or the given one, whose sources the user may all still read.</summary>
    public async Task<InvestigationResponse?> GetAsync(ClaimsPrincipal user, AiAccess access, Incident incident, CancellationToken cancellationToken,
        Guid? id = null)
    {
        var candidates = await db.AIInvestigations.AsNoTracking().Include(item => item.Sources).Include(item => item.RequestedBy)
            .Where(item => item.IncidentId == incident.Id && (id == null || item.Id == id))
            .OrderByDescending(item => item.CreatedAtUtc).Take(10).AsSplitQuery().ToListAsync(cancellationToken);
        foreach (var item in candidates)
        {
            // A report repeats text of its sources, so a colleague with fewer rights must not get it.
            // The same check hides it when a source is reopened, archived or no longer shared.
            var sources = item.Sources.Select(source => new AiSourceRef(source.SourceType, source.SourceId)).ToHashSet();
            if (!sources.IsSubsetOf(await authorization.ReadableSourcesAsync(user, access, sources, cancellationToken))) continue;
            auditContext.AddSources(sources);
            return new(item.Id, item.CreatedAtUtc, item.RequestedBy.DisplayName, item.Model, item.IncidentUpdatedAtUtc != incident.UpdatedAtUtc,
                JsonSerializer.Deserialize<InvestigationReport>(item.ReportJson, Json)!,
                (await feedback.GetAsync(access.UserId, [item.Id], cancellationToken)).GetValueOrDefault(item.Id));
        }
        return null;
    }

    public async Task<FeedbackOutcome> SaveFeedbackAsync(ClaimsPrincipal user, AiAccess access, Incident incident, Guid id, AiFeedbackRequest request,
        CancellationToken cancellationToken)
    {
        if (await GetAsync(user, access, incident, cancellationToken, id) is null) return FeedbackOutcome.NotFound;
        return await feedback.SaveAsync(access.UserId, AiResponseType.Investigation, id, request, cancellationToken);
    }
}
