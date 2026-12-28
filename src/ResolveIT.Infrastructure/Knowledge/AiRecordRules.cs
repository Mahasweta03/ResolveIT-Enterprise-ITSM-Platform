using System.Linq.Expressions;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Infrastructure.Knowledge;

public sealed record AiRecordText(string Title, string Text, string Redaction);

/// <summary>Which incidents and problems can be used by AI features, and the text used for them.</summary>
public static class AiRecordRules
{
    /// <summary>Increase this when the text below changes, so that all records are indexed again.</summary>
    private const string TextVersion = "2";

    /// <summary>Historical incidents: finished, with a recorded solution.</summary>
    public static readonly Expression<Func<Incident, bool>> UsableIncident = incident =>
        (incident.Status == IncidentStatus.Resolved || incident.Status == IncidentStatus.Closed) && incident.ResolutionSummary != null;

    /// <summary>Problems need a conclusion and an explicit approval.</summary>
    public static readonly Expression<Func<ProblemRecord, bool>> UsableProblem = problem =>
        problem.IsApproved &&
        (problem.Status == ProblemStatus.KnownError || problem.Status == ProblemStatus.Resolved || problem.Status == ProblemStatus.Closed);

    /// <summary>The access level stored with a problem in the vector database.</summary>
    public static string LevelOf(ProblemSharing sharing) => sharing == ProblemSharing.AllStaff ? nameof(KnowledgeAccessLevel.StaffOnly) : ManagersOnly;

    public const string ManagersOnly = "ManagersOnly";

    public static string ContentVersion(TextRedactor redactor) => $"{TextVersion}-{redactor.PolicyVersion}";

    // The solution comes first, because long text is cut at the end. Work notes are never included.
    public static AiRecordText TextOf(Incident incident, TextRedactor redactor) => Build(redactor, incident.Title,
        ("Incident", incident.TicketNumber), ("Title", incident.Title), ("Category", incident.Category), ("Priority", incident.Priority.ToString()[..2]),
        ("Application", incident.Application), ("Error message", incident.ErrorMessage), ("Root cause", incident.RootCause),
        ("Resolution", incident.ResolutionSummary), ("Resolved on", incident.ResolvedAtUtc?.ToString("yyyy-MM-dd")),
        ("Troubleshooting steps", incident.TroubleshootingSteps), ("Description", incident.Description));

    public static AiRecordText TextOf(ProblemRecord problem, TextRedactor redactor) => Build(redactor, problem.Title,
        ("Problem", problem.Title), ("Status", problem.Status.ToString()), ("Root cause", problem.RootCause),
        ("Workaround", problem.Workaround), ("Permanent solution", problem.PermanentSolution), ("Description", problem.Description));

    /// <summary>Splits text into parts the embedding service accepts, at spaces where possible.</summary>
    public static IEnumerable<string> Split(string text, int maxLength = 1800)
    {
        while (text.Length > maxLength)
        {
            var end = text.LastIndexOfAny([' ', '\n'], maxLength - 1, maxLength / 2);
            if (end < 0) end = maxLength;
            if (text[..end].Trim() is { Length: > 0 } part) yield return part;
            text = text[end..];
        }
        if (text.Trim() is { Length: > 0 } rest) yield return rest;
    }

    private static AiRecordText Build(TextRedactor redactor, string title, params (string Label, string? Value)[] fields)
    {
        // Each field is checked alone, so one that must be withheld does not remove the others.
        var results = fields.Where(field => !string.IsNullOrWhiteSpace(field.Value))
            .Select(field => (field.Label, Result: redactor.Redact(field.Value!.Trim()))).ToList();
        var safeTitle = redactor.Redact(title);
        return new(safeTitle.IsTrusted ? safeTitle.Text : "(title withheld)",
            string.Join('\n', results.Where(item => item.Result.IsTrusted).Select(item => $"{item.Label}: {item.Result.Text}")),
            RedactionService.Describe(results.Select(item => item.Result)));
    }
}
