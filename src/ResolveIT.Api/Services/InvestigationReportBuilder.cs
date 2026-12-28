using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Api.Services;

/// <summary>Turns the model's checked statements into the report. The ratings follow fixed rules; the model does not rate itself.</summary>
public sealed class InvestigationReportBuilder(Incident incident, string safeTitle, string? safeApplication, IReadOnlyDictionary<string, AiEvidence> evidence,
    bool hasNotes, IReadOnlyDictionary<Guid, SimilarIncident> similar, InvestigationResult result)
{
    private readonly List<string> _used = [];
    private readonly Dictionary<string, HashSet<string>> _quotes = [];

    /// <summary>The number of a source in the report, or null when it was not cited.</summary>
    public int? NumberOf(string key) => _used.IndexOf(key) is >= 0 and var index ? index + 1 : null;

    public InvestigationReport Build(List<string> limitations, IncidentSla? sla, DateTime now)
    {
        var issue = Cite(result.Issue);
        var symptoms = result.Symptoms.Select(Cite).OfType<CitedText>().ToList();
        // The model can only refer to incidents that were found for this user. Others are ignored here.
        var explanations = result.Similarities.Where(item => evidence.TryGetValue(item.SourceId, out var source) && source.Type == AiSourceType.Incident)
            .GroupBy(item => evidence[item.SourceId].SourceId)
            .ToDictionary(group => group.Key, group => Cite(new(group.First().Text, group.First().Citations)));
        var useful = evidence.Where(pair => result.Relevance.ContainsKey(pair.Key)).Select(pair => pair.Value.SourceId).ToHashSet();
        var incidents = similar.Values.Where(item => useful.Contains(item.Id)).OrderByDescending(item => item.RelevanceScore)
            .Select(item => new InvestigationIncident(item.Id, item.TicketNumber, item.Title, explanations.GetValueOrDefault(item.Id),
                item.RootCause, item.Resolution, item.RelevanceScore, item.IsDemoData)).ToList();
        var causes = result.Causes.Select(item => (item, Cited: Cite(new(item.Text, item.Citations)))).Where(pair => pair.Cited is not null)
            .Select(pair => new InvestigationCauseItem(pair.Cited!.Text, pair.Cited.Sources, pair.item.MissingInformation)).ToList();
        var steps = result.Steps.Select(item => (item, Cited: Cite(new(item.Text, item.Citations)))).Where(pair => pair.Cited is not null)
            .Select(pair => new InvestigationStepItem(pair.Cited!.Text, pair.item.Explanation, pair.item.ChangesSystem, pair.Cited.Sources)).ToList();
        var next = Cite(result.NextAction);
        // These three come from the incident's own data, not from the model.
        var escalation = new List<CitedText>();
        if (incident.Priority == IncidentPriority.P1Critical) escalation.Add(new("This is a critical incident (P1).", []));
        if (sla is { ResolvedAtUtc: null } && sla.ResolutionDeadlineUtc < now) escalation.Add(new("The deadline for the resolution has passed.", []));
        else if (sla is { RespondedAtUtc: null } && sla.ResponseDeadlineUtc < now) escalation.Add(new("The deadline for the first response has passed.", []));
        escalation.AddRange(result.Escalation.Select(Cite).OfType<CitedText>());

        var sources = _used.Select(Describe).ToList();
        var direct = causes.SelectMany(item => item.Sources).Concat(steps.SelectMany(item => item.Sources)).Distinct()
            .Select(number => sources[number - 1]).Where(source => source.Relevance == "Direct").Select(source => source.SourceId).Distinct().Count();
        var (strength, explanation) = (causes.Count + steps.Count, direct) switch
        {
            (0, _) => ("None", "No cause or step could be supported by a source."),
            (_, 0) => ("Weak", "No source describes this problem directly."),
            (_, 1) => ("Moderate", "One source describes this problem directly."),
            _ => ("Strong", $"{direct} separate sources describe this problem directly.")
        };

        limitations.Insert(0, "Only this incident, and the documents, past incidents and problems you have access to were used.");
        if (evidence.Count == 0) limitations.Add("No related documents, past incidents or problems were found.");
        else if (result.Relevance.Count == 0) limitations.Add("Sources were found, but none was useful for this incident.");
        if (result.RemovedStatements > 0) limitations.Add($"{result.RemovedStatements} drafted statement(s) were removed because no source supported them.");
        if (incidents.Count > 0) limitations.Add("Past incidents describe what worked in one case. The cause can be different this time.");
        if (sources.Any(source => source.IsDemoData) || incidents.Any(item => item.IsDemoData))
            limitations.Add("Some sources are invented demo data, not real incidents.");
        return new(new(issue, symptoms, safeApplication, incident.Priority.ToString()[..2]), incidents, causes, steps, sources,
            new(strength, explanation, Assess(strength, causes.Count), limitations, result.MissingInformation),
            new(next, escalation, result.Diagnostics));
    }

    private AnswerConfidence Assess(string strength, int causes)
    {
        const string note = " This describes the evidence. It is not a probability that the cause is correct.";
        if (strength == "None") return new("None", "The report makes no recommendation, because nothing supports one.");
        if (strength == "Weak") return new("Low", "The sources help only in part." + note);
        if (causes == 0) return new("Low", "Steps were found, but no cause." + note);
        if (strength == "Strong" && result.RemovedStatements == 0 && result.MissingInformation.Count == 0)
            return new("High", "Several direct sources support the report, and no information is known to be missing." + note);
        return new("Medium", (strength == "Moderate" ? "Only one source describes the problem directly."
            : result.RemovedStatements > 0 ? "Several direct sources were found, but some drafted statements had no support and were removed."
            : "Several direct sources were found, but some information is missing.") + note);
    }

    /// <summary>Numbers the sources in the order of use. A statement whose sources were never sent is dropped.</summary>
    private CitedText? Cite(AnswerStatement? statement)
    {
        if (statement is null) return null;
        var numbers = new List<int>();
        foreach (var citation in statement.Citations)
        {
            var key = citation.EvidenceId;
            if (!(evidence.ContainsKey(key) || key == "INC" || (key == "NOTES" && hasNotes))) continue;
            if (!_quotes.TryGetValue(key, out var quotes)) { _used.Add(key); _quotes[key] = quotes = []; }
            quotes.Add(citation.Quote);
            numbers.Add(NumberOf(key)!.Value);
        }
        return numbers.Count == 0 ? null : new(statement.Text, numbers.Distinct().ToList());
    }

    private InvestigationSourceItem Describe(string key)
    {
        var number = NumberOf(key)!.Value;
        var quotes = _quotes[key].ToList();
        if (key == "INC") return new(number, "CurrentIncident", incident.Id, safeTitle, incident.TicketNumber, null, null, quotes, incident.IsDemoData);
        if (key == "NOTES") return new(number, "WorkNote", incident.Id, "Work notes of this incident", incident.TicketNumber, null, null, quotes, incident.IsDemoData);
        var item = evidence[key];
        return new(number, item.Type.ToString(), item.SourceId, item.Title, item.Reference, item.PageNumber,
            result.Relevance.GetValueOrDefault(key) == "direct" ? "Direct" : "Partial", quotes, item.IsDemoData);
    }
}
