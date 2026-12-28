using System.Security.Claims;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>SafeQuestion is null when the question could not be redacted, so nothing was sent. Used lists every source behind the text.</summary>
public sealed record AiAnswer(AskResponse Response, string? SafeQuestion, IReadOnlyList<AiSourceRef> Used);

/// <summary>Answers a question from evidence the user may read. Throws <see cref="AiServiceException"/> when unavailable.</summary>
public sealed class AiAnswerService(AiRetrievalService retrieval, IAiServiceClient ai, RedactionService redaction,
    ILogger<AiAnswerService> logger)
{
    private const int EvidenceLimit = 20;
    private const int MaxQuestion = 1000;
    private const string NoAnswer = "I could not find enough information in the sources available to you to answer this question.";

    /// <param name="previousQuestions">The user's own earlier questions, already redacted. They only help to understand this one.
    /// Earlier answers must never be passed on: text written by AI is not evidence.</param>
    public async Task<AiAnswer> AnswerAsync(ClaimsPrincipal user, AiAccess access, string question, IReadOnlyList<string> previousQuestions, bool includeWorkNotes,
        CancellationToken cancellationToken)
    {
        var safeQuestion = (await redaction.GetRedactorAsync(cancellationToken)).Redact(question);
        if (!safeQuestion.IsTrusted)
            return new(new(false, NoAnswer, [], ["Your question may contain sensitive data, so it was not sent. Remove any passwords or keys and try again."],
                new("None", "The question was not processed.")), null, []);
        question = safeQuestion.Text.Length <= MaxQuestion ? safeQuestion.Text : safeQuestion.Text[..MaxQuestion];
        var understood = await ai.UnderstandAsync(new(question, previousQuestions), cancellationToken);
        var (evidence, withheldNotes) = await retrieval.RetrieveAsync(user, access, understood.SearchQuery, EvidenceLimit, includeTickets: true, includeWorkNotes, cancellationToken);
        var byId = evidence.Select((item, index) => (Id: $"S{index + 1}", Item: item)).ToDictionary(pair => pair.Id, pair => pair.Item);
        var result = await ai.AnswerAsync(new AnswerRequest(understood.Question,
            byId.Select(pair => new AnswerEvidence(pair.Key, pair.Value.Title, pair.Value.Text)).ToList()), cancellationToken);
        // No question or answer text in the log: it can contain confidential information.
        logger.LogInformation("AI question by {UserId} ({Role}): {Outcome}, {Evidence} sources found, {Removed} statements removed",
            access.UserId, access.Role, result.Outcome, evidence.Count, result.RemovedStatements);
        var response = Build(result, byId, access, withheldNotes);
        if (previousQuestions.Count > 0 && !string.Equals(understood.Question, question, StringComparison.OrdinalIgnoreCase))
            response = response with { SearchedFor = understood.Question };
        // If the AI service does not say what it used, assume everything.
        var used = byId.Where(pair => result.UsedSources is null || result.UsedSources.Contains(pair.Key) ||
                result.Statements.Any(statement => statement.Citations.Any(citation => citation.EvidenceId == pair.Key)))
            .Select(pair => new AiSourceRef(pair.Value.Type, pair.Value.SourceId)).Distinct().ToList();
        return new(response, question, used);
    }

    private static AskResponse Build(AnswerResult result, Dictionary<string, AiEvidence> evidence, AiAccess access, int withheldNotes)
    {
        // The AI service has checked the citations. A source that was not sent is still refused here.
        var statements = result.Statements
            .Select(statement => (statement.Text, Citations: statement.Citations.Where(citation => evidence.ContainsKey(citation.EvidenceId)).ToList()))
            .Where(statement => statement.Citations.Count > 0).ToList();
        var limitations = new List<string> { access.Incidents is null
            ? "Only approved documents you have access to were searched."
            : "Only approved documents and finished tickets you have access to were searched." };
        if (withheldNotes > 0)
            limitations.Add($"{withheldNotes} work note(s) were left out because they may contain sensitive data.");
        limitations.AddRange(result.MissingInformation.Select(item => $"Not found in the sources: {item}"));
        if (result.Outcome != "answered" || statements.Count == 0)
            return new(false, NoAnswer, [], limitations, new("None", result.Outcome == "unverified"
                ? "An answer was drafted, but its citations did not support it, so it was discarded."
                : "No source answered the question, so no answer was written."));

        // Sources are numbered in the order the answer uses them.
        var used = statements.SelectMany(statement => statement.Citations).Select(citation => citation.EvidenceId).Distinct().ToList();
        var numbers = used.Select((id, index) => (id, Number: index + 1)).ToDictionary(pair => pair.id, pair => pair.Number);
        var answer = string.Join('\n', statements.Select(statement =>
            $"{statement.Text} {string.Concat(statement.Citations.Select(citation => $"[{numbers[citation.EvidenceId]}]"))}"));
        var sources = used.Select(id =>
        {
            var item = evidence[id];
            return new AskSource(numbers[id], item.Type.ToString(), item.SourceId, item.Title, item.Reference, item.PageNumber, item.ChunkId,
                IsDirect(id) ? "Direct" : "Partial",
                statements.SelectMany(statement => statement.Citations).Where(citation => citation.EvidenceId == id)
                    .Select(citation => citation.Quote).Distinct().ToList(), item.IsDemoData);
        }).ToList();
        if (result.RemovedStatements > 0)
            limitations.Add($"{result.RemovedStatements} drafted statement(s) were removed because no source supported them.");
        if (sources.Any(source => source.Type is nameof(AiSourceType.Incident) or nameof(AiSourceType.WorkNote)))
            limitations.Add("Past tickets describe what worked in one case. Check that it applies to yours.");
        if (sources.Any(source => source.IsDemoData))
            limitations.Add("Some sources are invented demo data, not real incidents.");
        return new(true, answer, sources, limitations, Assess());

        bool IsDirect(string id) => result.Relevance.GetValueOrDefault(id) == "direct";

        AnswerConfidence Assess()
        {
            const string note = " This describes the evidence. It is not a probability that the answer is correct.";
            if (!used.Any(IsDirect)) return new("Low", "The sources answer the question only in part." + note);
            if (result.RemovedStatements > 0) return new("Low", "Part of the drafted answer had no support in the sources and was removed." + note);
            if (result.MissingInformation.Count > 0) return new("Medium", "A source answers the question directly, but some of the requested information was not found." + note);
            return used.All(IsDirect)
                ? new("High", "Every statement quotes a source that answers the question directly." + note)
                : new("Medium", "Some statements rely on sources that answer the question only in part." + note);
        }
    }
}
