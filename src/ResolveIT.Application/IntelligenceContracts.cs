using System.ComponentModel.DataAnnotations;

namespace ResolveIT.Application;

/// <summary>Whole weeks, so that every point of the trend covers the same time.</summary>
public sealed record IntelligenceFilter([param: Range(1, 52)] int Weeks = 13, Guid? TeamId = null);

/// <summary>
/// Covers incidents created in the period that the user may read. Counts, distributions and times are aggregated by the database.
/// Patterns, errors, causes and methods group similar text of the newest AnalyzedIncidents incidents.
/// </summary>
public sealed record IntelligenceResponse(DateTime FromUtc, DateTime ToUtc, int Weeks, IReadOnlyList<IntelligenceTeam> Teams, bool AllTeams,
    int DemoIncidents, int AnalyzedIncidents, IntelligenceTotals Totals, IReadOnlyList<TrendPoint> Trend, IReadOnlyList<GroupMetric> Priorities,
    IReadOnlyList<GroupMetric> Categories, IReadOnlyList<ApplicationMetric> Applications, IReadOnlyList<HotspotMetric> Hotspots,
    IReadOnlyList<IncidentPattern> Patterns, IReadOnlyList<RecurringText> Errors, IReadOnlyList<RecurringText> RootCauses,
    IReadOnlyList<RecurringText> Methods, IReadOnlyList<ProvenResolution> Resolutions, KnowledgeGaps Gaps);
public sealed record IntelligenceTeam(Guid Id, string Name);
public sealed record IntelligenceTotals(int Incidents, int Previous, int Open, int Finished, double? AverageResolutionHours);
public sealed record TrendPoint(DateTime FromUtc, int Days, int Count);
public sealed record GroupMetric(string Name, int Count, double? AverageResolutionHours);
/// <summary>Name is null for incidents without an application.</summary>
public sealed record ApplicationMetric(string? Name, int Count, int Previous, int Open, int HighPriority, double? AverageResolutionHours);
public sealed record HotspotMetric(string Application, string Category, int Count);
public sealed record IncidentReference(Guid Id, string TicketNumber);
/// <summary>Similar incidents. HasProblemRecord counts only approved problems that the user may read.</summary>
public sealed record IncidentPattern(string Title, string Category, int Count, IReadOnlyList<string> Applications, DateTime FirstUtc, DateTime LastUtc,
    string? RootCause, bool HasProblemRecord, IReadOnlyList<IncidentReference> Incidents);
public sealed record RecurringText(string Text, int Count, IReadOnlyList<string> Applications);
/// <summary>The solution of a finished incident that was never reopened.</summary>
public sealed record ProvenResolution(string Resolution, string? RootCause, string? Application, IncidentReference Incident, int SimilarIncidents, double? Hours);
public sealed record KnowledgeGaps(int Finished, int WithoutRootCause, int WithoutSteps, int WithoutApplication, int PatternsWithoutProblem);

/// <summary>AI text about the metrics. Numbers in square brackets are not used: each statement lists its source numbers.</summary>
public sealed record IntelligenceSummary(IReadOnlyList<SummaryStatement> Patterns, IReadOnlyList<SummaryStatement> RootCauses,
    IReadOnlyList<SummaryStatement> Services, IReadOnlyList<SummaryStatement> Prevention, IReadOnlyList<SummaryStatement> Investigate,
    IReadOnlyList<SummarySource> Sources, int RemovedStatements, string Model, DateTime CreatedAtUtc);
public sealed record SummaryStatement(string Text, IReadOnlyList<int> Sources);
/// <summary>Type is Metric, Incident, Problem or Document.</summary>
public sealed record SummarySource(int Number, string Type, Guid? SourceId, string Title, int? PageNumber, IReadOnlyList<string> Quotes);
