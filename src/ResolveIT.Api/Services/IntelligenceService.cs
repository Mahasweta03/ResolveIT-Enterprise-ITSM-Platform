using System.Linq.Expressions;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Knowledge;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>Computes operational metrics. No AI is used here. Every query starts from the incidents the user may read.</summary>
public sealed partial class IntelligenceService(ResolveItDbContext db, AiAuthorizationService authorization, IncidentAccessService access,
    RedactionService redaction)
{
    private const int MaxAnalyzed = 1000, MaxRows = 10, MaxListedIncidents = 10, MaxText = 400;
    private const double PatternOverlap = 0.5, TextOverlap = 0.6;

    private sealed record Row(Guid Id, string TicketNumber, string Title, string Category, string? Application, string? ErrorMessage, string? RootCause,
        string? TroubleshootingSteps, string? ResolutionSummary, IncidentStatus Status, DateTime CreatedAtUtc, DateTime? ResolvedAtUtc);

    public async Task<IntelligenceResponse> GetAsync(ClaimsPrincipal user, IntelligenceFilter filter, CancellationToken cancellationToken)
    {
        var to = DateTime.UtcNow.Date.AddDays(1);
        var days = filter.Weeks * 7;
        var from = to.AddDays(-days);
        var readable = authorization.AnalyzableIncidents(user);
        // The team only narrows the scope. An unknown or foreign team gives an empty result.
        if (filter.TeamId is { } teamId) readable = readable.Where(item => item.TeamId == teamId);
        var current = readable.Where(item => item.CreatedAtUtc >= from && item.CreatedAtUtc < to);
        var previous = readable.Where(item => item.CreatedAtUtc >= from.AddDays(-days) && item.CreatedAtUtc < from);
        var finished = current.Where(item => (item.Status == IncidentStatus.Resolved || item.Status == IncidentStatus.Closed) && item.ResolvedAtUtc != null);
        // The in-memory database of the tests has no DATEDIFF.
        Expression<Func<Incident, double>> minutes = db.Database.IsSqlServer()
            ? item => EF.Functions.DateDiffMinute(item.CreatedAtUtc, item.ResolvedAtUtc!.Value)
            : item => (item.ResolvedAtUtc!.Value - item.CreatedAtUtc).TotalMinutes;

        var counts = await current.GroupBy(_ => 1).Select(group => new
        {
            Total = group.Count(), Demo = group.Count(item => item.IsDemoData),
            Open = group.Count(item => item.Status != IncidentStatus.Resolved && item.Status != IncidentStatus.Closed)
        }).FirstOrDefaultAsync(cancellationToken);
        var averageMinutes = await finished.Select(minutes).Select(value => (double?)value).AverageAsync(cancellationToken);
        var totals = new IntelligenceTotals(counts?.Total ?? 0, await previous.CountAsync(cancellationToken), counts?.Open ?? 0,
            (counts?.Total ?? 0) - (counts?.Open ?? 0), Hours(averageMinutes));

        var byDay = await current.GroupBy(item => item.CreatedAtUtc.Date).Select(group => new { Day = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.Day, item => item.Count, cancellationToken);
        var step = filter.Weeks <= 4 ? 1 : 7;
        var trend = Enumerable.Range(0, days / step).Select(index =>
        {
            var start = from.AddDays(index * step);
            return new TrendPoint(start, step, Enumerable.Range(0, step).Sum(day => byDay.GetValueOrDefault(start.AddDays(day))));
        }).ToList();

        var priorityTimes = await finished.GroupBy(item => item.Priority, minutes).Select(group => new { group.Key, Average = group.Average() })
            .ToDictionaryAsync(item => item.Key, item => item.Average, cancellationToken);
        var priorities = (await current.GroupBy(item => item.Priority).Select(group => new { group.Key, Count = group.Count() }).ToListAsync(cancellationToken))
            .OrderBy(item => item.Key).Select(item => new GroupMetric(PriorityName(item.Key), item.Count, Hours(Find(priorityTimes, item.Key)))).ToList();
        var categoryTimes = await finished.GroupBy(item => item.Category, minutes).Select(group => new { group.Key, Average = group.Average() })
            .ToDictionaryAsync(item => item.Key, item => item.Average, cancellationToken);
        var categories = (await current.GroupBy(item => item.Category).Select(group => new { group.Key, Count = group.Count() }).ToListAsync(cancellationToken))
            .OrderByDescending(item => item.Count).ThenBy(item => item.Key).Select(item => new GroupMetric(item.Key, item.Count, Hours(Find(categoryTimes, item.Key)))).ToList();

        const string none = "";
        var applicationTimes = await finished.GroupBy(item => item.Application ?? none, minutes).Select(group => new { group.Key, Average = group.Average() })
            .ToDictionaryAsync(item => item.Key, item => item.Average, cancellationToken);
        var applicationsBefore = await previous.GroupBy(item => item.Application ?? none).Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.Key, item => item.Count, cancellationToken);
        var applicationRows = await current.GroupBy(item => item.Application ?? none).Select(group => new
        {
            group.Key, Count = group.Count(),
            Open = group.Count(item => item.Status != IncidentStatus.Resolved && item.Status != IncidentStatus.Closed),
            High = group.Count(item => item.Priority == IncidentPriority.P1Critical || item.Priority == IncidentPriority.P2High)
        }).ToListAsync(cancellationToken);
        var hotspotRows = await current.Where(item => item.Application != null && item.Application != none)
            .GroupBy(item => new { item.Application, item.Category }).Select(group => new { group.Key.Application, group.Key.Category, Count = group.Count() })
            .Where(item => item.Count > 1).OrderByDescending(item => item.Count).ThenBy(item => item.Application).Take(MaxRows).ToListAsync(cancellationToken);
        var gaps = await current.Where(item => item.Status == IncidentStatus.Resolved || item.Status == IncidentStatus.Closed).GroupBy(_ => 1).Select(group => new
        {
            Cause = group.Count(item => item.RootCause == null || item.RootCause == none),
            Steps = group.Count(item => item.TroubleshootingSteps == null || item.TroubleshootingSteps == none),
            Application = group.Count(item => item.Application == null || item.Application == none)
        }).FirstOrDefaultAsync(cancellationToken);

        // Similar wording cannot be grouped by the database, so this part reads the newest incidents. Everything below is limited to them.
        var rows = await current.OrderByDescending(item => item.CreatedAtUtc).ThenBy(item => item.Id).Take(MaxAnalyzed)
            .Select(item => new Row(item.Id, item.TicketNumber, item.Title, item.Category, item.Application, item.ErrorMessage, item.RootCause,
                item.TroubleshootingSteps, item.ResolutionSummary, item.Status, item.CreatedAtUtc, item.ResolvedAtUtc)).ToListAsync(cancellationToken);
        var redactor = await redaction.GetRedactorAsync(cancellationToken);
        var groups = Recurring(TextGrouper.Group(rows, row => $"{row.Title} {row.ErrorMessage}", PatternOverlap, row => row.Category, row => row.Application));
        var linked = await LinkedIncidentsAsync(user, groups.SelectMany(group => group), cancellationToken);
        var patterns = groups.Select(group => (Group: group, HasProblem: group.Any(row => linked.Contains(row.Id)))).ToList();
        var causes = Recurring(TextGrouper.Group(rows, row => row.RootCause, TextOverlap));
        var errors = Recurring(TextGrouper.Group(rows, row => row.ErrorMessage, TextOverlap));
        // One incident counts once for each method, even if it lists a step twice.
        var methods = TextGrouper.Group(rows.SelectMany(row => StepsOf(row).Select(text => (Row: row, Text: text))), item => item.Text, TextOverlap, null, item => item.Row.Application)
            .Select(group => (group[0].Text, Rows: group.Select(item => item.Row).DistinctBy(row => row.Id).ToList()))
            .Where(group => group.Rows.Count > 1).OrderByDescending(group => group.Rows.Count).Take(MaxRows).ToList();

        return new(from, to.AddTicks(-1), filter.Weeks,
            await access.ApplyTeamReadScope(user, db.Teams.AsNoTracking()).OrderBy(team => team.Name).Select(team => new IntelligenceTeam(team.Id, team.Name)).ToListAsync(cancellationToken),
            IncidentAccessService.IsAdministrator(user), counts?.Demo ?? 0, rows.Count, totals, trend, priorities, categories,
            applicationRows.OrderByDescending(item => item.Count).ThenBy(item => item.Key).Select(item => new ApplicationMetric(item.Key.Length == 0 ? null : Safe(item.Key),
                item.Count, applicationsBefore.GetValueOrDefault(item.Key), item.Open, item.High, Hours(Find(applicationTimes, item.Key)))).Take(MaxRows).ToList(),
            hotspotRows.Select(item => new HotspotMetric(Safe(item.Application) ?? string.Empty, item.Category, item.Count)).ToList(),
            patterns.Take(MaxRows).Select(item => new IncidentPattern(Safe(item.Group[0].Title)!, item.Group[0].Category, item.Group.Count, ApplicationsOf(item.Group),
                item.Group.Min(row => row.CreatedAtUtc), item.Group.Max(row => row.CreatedAtUtc), Safe(item.Group.Find(row => !string.IsNullOrWhiteSpace(row.RootCause))?.RootCause),
                item.HasProblem, item.Group.Take(MaxListedIncidents).Select(Reference).ToList())).ToList(),
            Texts(errors, row => row.ErrorMessage), Texts(causes, row => row.RootCause),
            methods.Select(item => new RecurringText(Safe(item.Text)!, item.Rows.Count, ApplicationsOf(item.Rows))).ToList(),
            await ResolutionsAsync(groups, Safe, cancellationToken),
            new(totals.Finished, gaps?.Cause ?? 0, gaps?.Steps ?? 0, gaps?.Application ?? 0, patterns.Count(item => !item.HasProblem)));

        IReadOnlyList<RecurringText> Texts(List<List<Row>> found, Func<Row, string?> text) =>
            found.Take(MaxRows).Select(group => new RecurringText(Safe(text(group[0]))!, group.Count, ApplicationsOf(group))).ToList();

        IReadOnlyList<string> ApplicationsOf(IEnumerable<Row> items) => items.Select(row => row.Application).Where(name => !string.IsNullOrWhiteSpace(name))
            .GroupBy(name => name).OrderByDescending(group => group.Count()).ThenBy(group => group.Key).Take(5).Select(group => Safe(group.Key)!).ToList();

        string? Safe(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var result = redactor.Redact(text.Trim());
            return !result.IsTrusted ? Withheld : result.Text.Length <= MaxText ? result.Text : result.Text[..(MaxText - 1)] + "…";
        }
    }

    public const string Withheld = "(withheld: it may contain sensitive data)";

    /// <summary>Incidents that are linked to an approved problem the user may read.</summary>
    private async Task<HashSet<Guid>> LinkedIncidentsAsync(ClaimsPrincipal user, IEnumerable<Row> rows, CancellationToken cancellationToken)
    {
        var problems = authorization.ReadableProblems(user);
        var ids = rows.Select(row => row.Id).ToList();
        return (await db.Set<ProblemIncidentLink>().AsNoTracking().Where(link => ids.Contains(link.IncidentId) && problems.Any(problem => problem.Id == link.ProblemRecordId))
            .Select(link => link.IncidentId).ToListAsync(cancellationToken)).ToHashSet();
    }

    private async Task<IReadOnlyList<ProvenResolution>> ResolutionsAsync(List<List<Row>> groups, Func<string?, string?> safe, CancellationToken cancellationToken)
    {
        var solved = groups.Select(group => group.Where(row => row.Status is IncidentStatus.Resolved or IncidentStatus.Closed && !string.IsNullOrWhiteSpace(row.ResolutionSummary)).ToList()).ToList();
        var ids = solved.SelectMany(group => group).Select(row => row.Id).ToList();
        var reopened = (await db.IncidentHistory.AsNoTracking().Where(item => ids.Contains(item.IncidentId) && item.Steps.Any(step => step.Action == "Reopened"))
            .Select(item => item.IncidentId).ToListAsync(cancellationToken)).ToHashSet();
        return solved.Select((group, index) => (Best: group.Find(row => !reopened.Contains(row.Id)), groups[index].Count)).Where(item => item.Best is not null).Take(MaxRows)
            .Select(item => new ProvenResolution(safe(item.Best!.ResolutionSummary)!, safe(item.Best.RootCause), safe(item.Best.Application), Reference(item.Best), item.Count,
                item.Best.ResolvedAtUtc is { } resolved ? Math.Round((resolved - item.Best.CreatedAtUtc).TotalHours, 1) : null)).ToList();
    }

    private static List<List<Row>> Recurring(List<List<Row>> groups) =>
        groups.Where(group => group.Count > 1).OrderByDescending(group => group.Count).ThenByDescending(group => group[0].CreatedAtUtc).ToList();

    private static IncidentReference Reference(Row row) => new(row.Id, row.TicketNumber);
    private static IEnumerable<string> StepsOf(Row row) => (row.TroubleshootingSteps ?? string.Empty).Split('\n')
        .Select(line => StepNumber().Replace(line.Trim(), string.Empty)).Where(line => line.Length > 0);
    private static double? Hours(double? minutes) => minutes is null ? null : Math.Round(minutes.Value / 60, 1);
    private static double? Find<TKey>(Dictionary<TKey, double> values, TKey key) where TKey : notnull => values.TryGetValue(key, out var value) ? value : null;
    private static string PriorityName(IncidentPriority priority) => $"{priority.ToString()[..2]} {priority.ToString()[2..]}";

    [GeneratedRegex(@"^(?:\d+[.)]|[-*•])\s*")]
    private static partial Regex StepNumber();
}
