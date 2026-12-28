using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Api.Services;

public enum AskOutcome { Answered, NotFound, SensitiveQuestion, TooLong }

/// <summary>
/// Stores conversations with the assistant. Only the owner can open one. Every read checks in SQL Server that the user may still
/// use all sources behind each answer, and hides the answer and its question otherwise.
/// </summary>
public sealed class ConversationService(ResolveItDbContext db, AiAuthorizationService authorization, AiAnswerService answers, AiFeedbackService feedback, IAuditLogService audit,
    AiAuditContext auditContext)
{
    private const int MaxListed = 100, MaxQuestions = 100, MaxContextQuestions = 5, MaxTitle = 80;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>What is kept with an answer. Used also contains sources that were not cited.</summary>
    private sealed record Metadata(AskResponse Answer, IReadOnlyList<AiSourceRef> Used);

    public async Task<ConversationListResponse> ListAsync(ClaimsPrincipal user, AiAccess access, CancellationToken cancellationToken)
    {
        var items = await Own(access).AsNoTracking().OrderByDescending(item => item.UpdatedAtUtc).Take(MaxListed)
            .Select(item => new
            {
                item.Id, item.Title, item.UpdatedAtUtc,
                First = item.Messages.Where(message => message.Role == AiMessageRole.Assistant).OrderBy(message => message.CreatedAtUtc)
                    .Select(message => message.SourceMetadata).FirstOrDefault()
            }).ToListAsync(cancellationToken);
        // The title is the first question, so it is hidden together with the first answer.
        var used = items.ToDictionary(item => item.Id, item => Parse(item.First)?.Used);
        var readable = await authorization.ReadableSourcesAsync(user, access, used.Values.SelectMany(sources => sources ?? []), cancellationToken);
        return new(items.Select(item => new ConversationSummary(item.Id,
            used[item.Id]?.All(readable.Contains) == true ? item.Title : null, item.UpdatedAtUtc)).ToList(), access.WorkNotes);
    }

    public async Task<ConversationResponse?> GetAsync(ClaimsPrincipal user, AiAccess access, Guid id, CancellationToken cancellationToken)
    {
        var conversation = await Own(access).AsNoTracking().Include(item => item.Messages).FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (conversation is null) return null;
        var messages = conversation.Messages.OrderBy(message => message.CreatedAtUtc).ToList();
        var metadata = messages.Select(message => Parse(message.SourceMetadata)).ToList();
        var readable = await authorization.ReadableSourcesAsync(user, access, metadata.SelectMany(item => item?.Used ?? []), cancellationToken);
        auditContext.AddSources(readable);
        var ratings = await feedback.GetAsync(access.UserId, messages.Select(message => message.Id).ToList(), cancellationToken);
        var result = new List<ConversationMessage>();
        for (var i = 0; i < messages.Count; i++)
        {
            // A question can repeat what an answer said, so it follows its answer. Unreadable metadata also hides both.
            var answer = messages[i].Role == AiMessageRole.Assistant ? metadata[i] : metadata.ElementAtOrDefault(i + 1);
            var hidden = answer is null || !answer.Used.All(readable.Contains);
            var isAnswer = messages[i].Role == AiMessageRole.Assistant;
            result.Add(new(messages[i].Id, messages[i].Role.ToString(), messages[i].CreatedAtUtc, hidden, hidden ? null : messages[i].Message,
                hidden || !isAnswer ? null : answer!.Answer,
                hidden ? null : ratings.GetValueOrDefault(messages[i].Id)));
        }
        return new(conversation.Id, result.FirstOrDefault()?.IsHidden == false ? conversation.Title : null, conversation.UpdatedAtUtc, result);
    }

    /// <summary>
    /// Asks a question in a new conversation (id is null) or an existing one. Nothing is stored when it fails.
    /// Throws <see cref="AiServiceException"/> when the assistant is unavailable.
    /// </summary>
    public async Task<(AskOutcome Outcome, ConversationResponse? Conversation)> AskAsync(ClaimsPrincipal user, AiAccess access, Guid? id, AskRequest request,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> previous = [];
        if (id is not null)
        {
            var existing = await GetAsync(user, access, id.Value, cancellationToken);
            if (existing is null) return (AskOutcome.NotFound, null);
            var questions = existing.Messages.Where(message => message.Role == nameof(AiMessageRole.User)).ToList();
            if (questions.Count >= MaxQuestions) return (AskOutcome.TooLong, null);
            // Only the user's own questions are context, never answers. Hidden questions are left out.
            previous = questions.Where(message => !message.IsHidden).TakeLast(MaxContextQuestions).Select(message => message.Text!).ToList();
        }

        var answer = await answers.AnswerAsync(user, access, request.Question.Trim(), previous, request.IncludeWorkNotes, cancellationToken);
        if (answer.SafeQuestion is null) return (AskOutcome.SensitiveQuestion, null);

        var now = DateTime.UtcNow;
        var conversation = id is null ? null : await Own(access).FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (id is not null && conversation is null) return (AskOutcome.NotFound, null); // Deleted while the answer was written.
        if (conversation is null)
        {
            var title = answer.SafeQuestion.ReplaceLineEndings(" ");
            db.Add(conversation = new AiConversation
            {
                UserId = access.UserId, CreatedAtUtc = now, Title = title.Length <= MaxTitle ? title : title[..(MaxTitle - 1)] + "…"
            });
        }
        conversation.UpdatedAtUtc = now;
        conversation.IsStaffOnly |= IsStaff(access);
        db.AddRange(
            new AiConversationMessage { ConversationId = conversation.Id, Role = AiMessageRole.User, Message = answer.SafeQuestion, CreatedAtUtc = now },
            // One tick later, so that an answer always follows its question.
            new AiConversationMessage { ConversationId = conversation.Id, Role = AiMessageRole.Assistant, Message = answer.Response.Answer,
                CreatedAtUtc = now.AddTicks(1), SourceMetadata = JsonSerializer.Serialize(new Metadata(answer.Response, answer.Used), Json) });
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) when (id is not null)
        {
            db.ChangeTracker.Clear();
            if (await db.AIConversations.AnyAsync(item => item.Id == id, cancellationToken)) throw;
            return (AskOutcome.NotFound, null); // Deleted in this moment.
        }
        db.ChangeTracker.Clear();
        auditContext.CreatedId = conversation.Id;
        return (AskOutcome.Answered, await GetAsync(user, access, conversation.Id, cancellationToken));
    }

    public async Task<bool> DeleteAsync(AiAccess access, Guid id, CancellationToken cancellationToken)
    {
        var conversation = await Own(access).Include(item => item.Messages).FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (conversation is null) return false;
        // Feedback has no foreign key to the message, so it is removed here. A comment can repeat what the answer said.
        var messageIds = conversation.Messages.Select(message => message.Id).ToList();
        db.RemoveRange(await db.AIFeedback.Where(item => messageIds.Contains(item.ResponseId)).ToListAsync(cancellationToken));
        db.Remove(conversation);
        audit.Record(access.UserId, "AI conversation deleted", "AIConversation", id.ToString(), $"Messages: {conversation.Messages.Count}", DateTime.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<FeedbackOutcome> SaveFeedbackAsync(ClaimsPrincipal user, AiAccess access, Guid id, Guid messageId, AiFeedbackRequest request,
        CancellationToken cancellationToken)
    {
        var conversation = await GetAsync(user, access, id, cancellationToken);
        if (conversation?.Messages.Any(item => item.Id == messageId && item.Answer is not null) != true) return FeedbackOutcome.NotFound;
        return await feedback.SaveAsync(access.UserId, AiResponseType.Answer, messageId, request, cancellationToken);
    }

    /// <summary>The user's own conversations. Those from a time as staff are closed to employees.</summary>
    private IQueryable<AiConversation> Own(AiAccess access)
    {
        var isStaff = IsStaff(access);
        return db.AIConversations.Where(item => item.UserId == access.UserId && (isStaff || !item.IsStaffOnly));
    }

    private static bool IsStaff(AiAccess access) => access.Role != ApplicationRoles.Requester;

    private static Metadata? Parse(string? json)
    {
        try { return json is null ? null : JsonSerializer.Deserialize<Metadata>(json, Json); }
        catch (JsonException) { return null; }
    }
}
