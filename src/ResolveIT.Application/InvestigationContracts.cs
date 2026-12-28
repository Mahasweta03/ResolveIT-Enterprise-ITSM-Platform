
namespace ResolveIT.Application;

/// <summary>An AI report for human review. All text is plain text. Sources are numbers in <see cref="Sources"/>.</summary>
public sealed record InvestigationReport(InvestigationSummary Summary, IReadOnlyList<InvestigationIncident> SimilarIncidents,
    IReadOnlyList<InvestigationCauseItem> PotentialCauses, IReadOnlyList<InvestigationStepItem> Steps,
    IReadOnlyList<InvestigationSourceItem> Sources, InvestigationAssessment Assessment, InvestigationRecommendation Recommendation);

public sealed record CitedText(string Text, IReadOnlyList<int> Sources);
public sealed record InvestigationSummary(CitedText? Issue, IReadOnlyList<CitedText> Symptoms, string? Application, string Priority);
/// <summary>Explanation is null when no verified explanation was written. The incident was then found by similar text only.</summary>
public sealed record InvestigationIncident(Guid Id, string TicketNumber, string Title, CitedText? Explanation, string? RootCause,
    string? Resolution, double RelevanceScore, bool IsDemoData);
public sealed record InvestigationCauseItem(string Text, IReadOnlyList<int> Sources, IReadOnlyList<string> MissingInformation);
/// <summary>ChangesSystem marks a step that needs approval before anyone does it.</summary>
public sealed record InvestigationStepItem(string Text, string Explanation, bool ChangesSystem, IReadOnlyList<int> Sources);
/// <summary>Type is CurrentIncident, WorkNote, Document, Incident or Problem. Quotes are exact text from the source.</summary>
public sealed record InvestigationSourceItem(int Number, string Type, Guid SourceId, string Title, string? Reference, int? PageNumber,
    string? Relevance, IReadOnlyList<string> Quotes, bool IsDemoData);
/// <summary>EvidenceStrength is Strong, Moderate, Weak or None. Both ratings follow fixed rules and are not probabilities.</summary>
public sealed record InvestigationAssessment(string EvidenceStrength, string EvidenceExplanation, AnswerConfidence Confidence,
    IReadOnlyList<string> Limitations, IReadOnlyList<string> AdditionalInformation);
public sealed record InvestigationRecommendation(CitedText? NextAction, IReadOnlyList<CitedText> Escalation, IReadOnlyList<string> Diagnostics);

/// <summary>IsOutdated: the incident changed after the report was written.</summary>
public sealed record InvestigationResponse(Guid Id, DateTime CreatedAtUtc, string RequestedBy, string Model, bool IsOutdated,
    InvestigationReport Report, AiFeedbackItem? MyFeedback);
