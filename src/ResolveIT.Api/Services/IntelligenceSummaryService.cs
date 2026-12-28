using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>
/// Lets the model explain metrics that <see cref="IntelligenceService"/> has computed. The metrics are computed again for each summary, never
/// taken from the browser. The result is not stored. Throws <see cref="AiServiceException"/> when unavailable.
/// </summary>
public sealed class IntelligenceSummaryService(ResolveItDbContext db, IntelligenceService intelligence, AiAuthorizationService authorization,
    AiRetrievalService retrieval, IAiServiceClient ai, RedactionService redaction, IAuditLogService audit)
{
    private const int MaxFactsPerTopic = 5, MaxPatternSearches = 3, MaxSources = 12, MaxSourceText = 1500;

    /// <summary>Returns null when there are no incidents to explain.</summary>
    public async Task<IntelligenceSummary?> CreateAsync(ClaimsPrincipal user, AiAccess access, IntelligenceFilter filter, CancellationToken cancellationToken)
    {
        var data = await intelligence.GetAsync(user, filter, cancellationToken);
        if (data.Totals.Incidents == 0) return null;
        var facts = Facts(data).Where(fact => !fact.Text.Contains(IntelligenceService.Withheld)).ToList();
        var evidence = await FindEvidenceAsync(user, access, data, cancellationToken);
        var sources = facts.Select((fact, index) => (Id: $"M{index + 1}", Type: "Metric", SourceId: (Guid?)null, fact.Title, Page: (int?)null, fact.Text))
            .Concat(evidence.Select((item, index) => (Id: $"S{index + 1}", Type: item.Type.ToString(), SourceId: (Guid?)item.SourceId,
                Title: item.Type == AiSourceType.Incident ? $"{item.Reference}: {item.Title}" : item.Title, Page: item.PageNumber, item.Text)))
            .ToDictionary(item => item.Id);
        audit.Record(access.UserId, "AI operational summary created", "Intelligence", filter.TeamId?.ToString() ?? "All permitted teams",
            $"Weeks: {filter.Weeks}; metrics: {facts.Count}; sources: {evidence.Count}", DateTime.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        var result = await ai.SummarizeAsync(new(Select("Metric", true), Select("Metric", false)), cancellationToken);

        var numbers = new Dictionary<string, int>();
        var quotes = new Dictionary<string, List<string>>();
        var summary = new IntelligenceSummary(Map(result.Patterns), Map(result.RootCauses), Map(result.Services), Map(result.Prevention), Map(result.Investigate),
            [], result.RemovedStatements, result.Model, DateTime.UtcNow);
        return summary with
        {
            Sources = numbers.Select(pair => new SummarySource(pair.Value, sources[pair.Key].Type, sources[pair.Key].SourceId, sources[pair.Key].Title,
                sources[pair.Key].Page, quotes[pair.Key].Distinct().ToList())).ToList()
        };

        IReadOnlyList<AnswerEvidence> Select(string type, bool equal) =>
            sources.Values.Where(item => item.Type == type == equal).Select(item => new AnswerEvidence(item.Id, item.Title, item.Text)).ToList();

        // The AI service has checked the citations. A source that was not sent is still refused here.
        IReadOnlyList<SummaryStatement> Map(IReadOnlyList<AnswerStatement> statements) => statements
            .Select(statement => (statement.Text, Citations: statement.Citations.Where(citation => sources.ContainsKey(citation.EvidenceId)).ToList()))
            .Where(statement => statement.Citations.Count > 0).Select(statement => new SummaryStatement(statement.Text, statement.Citations.Select(citation =>
            {
                numbers.TryAdd(citation.EvidenceId, numbers.Count + 1);
                if (!quotes.TryGetValue(citation.EvidenceId, out var list)) quotes[citation.EvidenceId] = list = [];
                list.Add(citation.Quote);
                return numbers[citation.EvidenceId];
            }).Distinct().ToList())).ToList();
    }

    /// <summary>One solved incident of each frequent pattern, and documents and approved problems about them.</summary>
    private async Task<List<AiEvidence>> FindEvidenceAsync(ClaimsPrincipal user, AiAccess access, IntelligenceResponse data, CancellationToken cancellationToken)
    {
        var redactor = await redaction.GetRedactorAsync(cancellationToken);
        var ids = data.Resolutions.Take(MaxFactsPerTopic).Select(item => item.Incident.Id).ToList();
        var incidents = await authorization.ReadableIncidents(user).Where(item => ids.Contains(item.Id)).ToListAsync(cancellationToken);
        var evidence = incidents.OrderBy(item => ids.IndexOf(item.Id)).Select(item =>
        {
            var text = AiRecordRules.TextOf(item, redactor);
            return new AiEvidence(AiSourceType.Incident, item.Id, text.Title, item.TicketNumber, null, null, Cut(text.Text), 0, item.IsDemoData);
        }).ToList();
        foreach (var pattern in data.Patterns.Take(MaxPatternSearches).Where(pattern => pattern.Title != IntelligenceService.Withheld))
        {
            var found = await retrieval.RetrieveAsync(user, access with { Incidents = null }, $"{pattern.Title}\n{pattern.RootCause}", 4,
                includeTickets: true, includeWorkNotes: false, cancellationToken);
            evidence.AddRange(found.Evidence.Where(item => item.Type is AiSourceType.Document or AiSourceType.Problem).Select(item => item with { Text = Cut(item.Text) }));
        }
        return evidence.Where(item => item.Text.Length > 0).DistinctBy(item => (item.Type, item.SourceId, item.ChunkId)).Take(MaxSources).ToList();

        static string Cut(string text) => text.Length <= MaxSourceText ? text : text[..MaxSourceText];
    }

    /// <summary>Writes the metrics as sentences. All text in the response is already redacted.</summary>
    private static IEnumerable<(string Title, string Text)> Facts(IntelligenceResponse data)
    {
        var totals = data.Totals;
        yield return ("Incidents", $"{Count(totals.Incidents)} created from {Date(data.FromUtc)} to {Date(data.ToUtc)}. In the {data.Weeks} weeks before, the number was {totals.Previous}.");
        yield return ("Status", $"{Count(totals.Open)} still open and {totals.Finished} finished.");
        if (totals.AverageResolutionHours is { } average) yield return ("Resolution time", $"The average resolution time is {Number(average)} hours.");
        foreach (var item in data.Priorities) yield return ("Priority", $"Priority {item.Name}: {Count(item.Count)}{Time(item.AverageResolutionHours)}.");
        foreach (var item in data.Categories.Take(MaxFactsPerTopic)) yield return ("Category", $"Category {item.Name}: {Count(item.Count)}{Time(item.AverageResolutionHours)}.");
        foreach (var item in data.Applications.Where(item => item.Name is not null).Take(MaxFactsPerTopic))
            yield return ("Application", $"Application {item.Name}: {Count(item.Count)}, {item.Open} open, {item.HighPriority} with priority P1 or P2{Time(item.AverageResolutionHours)}. In the {data.Weeks} weeks before, the number was {item.Previous}.");
        foreach (var item in data.Patterns.Take(MaxFactsPerTopic))
            yield return ("Recurring pattern", $"Recurring pattern \"{item.Title}\": {Count(item.Count)}{In(item.Applications)} from {Date(item.FirstUtc)} to {Date(item.LastUtc)}. " +
                (item.HasProblemRecord ? "It has an approved problem record." : "It has no approved problem record."));
        foreach (var item in data.RootCauses.Take(MaxFactsPerTopic)) yield return ("Root cause", $"Root cause recorded in {Count(item.Count)}{In(item.Applications)}: \"{item.Text}\"");
        foreach (var item in data.Errors.Take(MaxFactsPerTopic)) yield return ("Error message", $"Error message seen in {Count(item.Count)}{In(item.Applications)}: \"{item.Text}\"");
        foreach (var item in data.Methods.Take(MaxFactsPerTopic)) yield return ("Troubleshooting", $"Troubleshooting step used in {Count(item.Count)}: \"{item.Text}\"");
        if (data.Gaps.WithoutRootCause > 0) yield return ("Missing records", $"{Count(data.Gaps.WithoutRootCause)} finished without a recorded root cause.");
        if (data.Gaps.PatternsWithoutProblem > 0) yield return ("Missing records", $"{data.Gaps.PatternsWithoutProblem} recurring patterns have no approved problem record.");

        static string Count(int count) => count == 1 ? "1 incident" : $"{count} incidents";
        static string Time(double? hours) => hours is null ? string.Empty : $", average resolution time {Number(hours.Value)} hours";
        static string In(IReadOnlyList<string> names) => names.Count == 0 ? string.Empty : $" in {string.Join(", ", names)}";
        static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
        static string Date(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
