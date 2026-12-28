using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>Finds finished incidents like a given one, only among those the user may read. Throws <see cref="AiServiceException"/> when unavailable.</summary>
public sealed class SimilarIncidentService(ResolveItDbContext db, AiAuthorizationService authorization, IAiServiceClient ai,
    RedactionService redaction, IAuditLogService audit, AiAuditContext auditContext, IConfiguration configuration)
{
    private const int MaxResults = 5;
    // A long incident can take several of these.
    private const int Candidates = 30;
    private const int MaxQueryLength = 1800;
    private const string Note = "The relevance score compares the meaning of the texts. A high score does not mean that the cause is the same.";

    public async Task<SimilarIncidentsResponse> FindAsync(ClaimsPrincipal user, AiAccess access, Incident incident, CancellationToken cancellationToken)
    {
        var redactor = await redaction.GetRedactorAsync(cancellationToken);
        var query = BuildQuery(incident, redactor);
        if (query.Length == 0) return new([], "This incident's text could not be checked for sensitive data, so no search was made.");
        var minimum = configuration.GetValue("SimilarIncidents:MinimumSimilarity", 0.3);
        // The team filter is part of the search, so other teams' incidents are never candidates.
        var hits = await ai.SearchIndexAsync(new VectorSearchRequest(query, Candidates, [], null, access.Incidents), cancellationToken);
        var scores = hits.Where(hit => hit.SourceType == "incident" && hit.DocumentId != incident.Id && hit.Similarity >= minimum)
            .GroupBy(hit => hit.DocumentId).ToDictionary(group => group.Key, group => group.Max(hit => hit.Similarity));

        // SQL Server decides again, because the index can be out of date.
        var ids = scores.Keys.ToList();
        var found = ids.Count == 0 ? [] : await authorization.ReadableIncidents(user).Include(item => item.Team)
            .Where(item => ids.Contains(item.Id)).ToListAsync(cancellationToken);
        var items = found.OrderByDescending(item => scores[item.Id]).ThenByDescending(item => item.ResolvedAtUtc).Take(MaxResults)
            .Select(item => new SimilarIncident(item.Id, item.TicketNumber, Safe(item.Title)!, item.Category, item.Application, item.Team?.Name,
                Safe(item.RootCause), Safe(item.ResolutionSummary), item.ResolvedAtUtc, Math.Round(Math.Clamp(scores[item.Id], 0, 1), 2),
                item.IsDemoData)).ToList();
        auditContext.AddSources(items.Select(item => new AiSourceRef(AiSourceType.Incident, item.Id)));
        audit.Record(access.UserId, "Similar incidents searched", "Incident", incident.Id.ToString(), $"Results: {items.Count}", DateTime.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return new(items, Note);

        string? Safe(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var result = redactor.Redact(text);
            return result.IsTrusted ? result.Text : "(withheld: it may contain sensitive data)";
        }
    }

    /// <summary>The technical facts come first, because long text is cut at the end. Work notes are never used.</summary>
    public static string BuildQuery(Incident incident, TextRedactor redactor)
    {
        var parts = new[] { ("Title", incident.Title), ("Application", incident.Application), ("Error message", incident.ErrorMessage),
                ("Category", incident.Category), ("Description", incident.Description) }
            .Where(part => !string.IsNullOrWhiteSpace(part.Item2))
            .Select(part => (Label: part.Item1, Result: redactor.Redact(part.Item2!.Trim()))).Where(part => part.Result.IsTrusted).ToList();
        if (!parts.Any(part => part.Label is "Title" or "Description" or "Error message")) return string.Empty;
        var terms = TechnicalTerm.Matches(string.Join('\n', parts.Select(part => part.Result.Text))).Select(match => match.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(15).ToList();
        var lines = parts.Select(part => $"{part.Label}: {part.Result.Text}").ToList();
        if (terms.Count > 0) lines.Insert(lines.Count - 1, $"Technical terms: {string.Join(", ", terms)}");
        var query = string.Join('\n', lines);
        return query.Length <= MaxQueryLength ? query : query[..MaxQueryLength];
    }

    // Exception names, hexadecimal and vendor codes, HTTP statuses and numbered errors.
    // NonBacktracking needs no time limit, so a busy server cannot make the search fail.
    private static readonly Regex TechnicalTerm = new(@"\b(?:\w+(?:Exception|Error)|0x[0-9A-Fa-f]{4,}|[A-Z]{2,}[-_]\d{2,}|HTTP\s\d{3}|(?:error|code|status|event)\s(?:id\s)?\d{2,6})\b",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
}
