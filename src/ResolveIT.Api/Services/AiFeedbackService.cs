using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

public enum FeedbackOutcome { Saved, NotFound, SensitiveComment }

public static class FeedbackResults
{
    public static IActionResult ToResult(this ControllerBase controller, FeedbackOutcome outcome) => outcome switch
    {
        FeedbackOutcome.Saved => controller.NoContent(),
        FeedbackOutcome.SensitiveComment => controller.UnprocessableEntity(new { message = "Your comment may contain sensitive data, so it was not saved. Remove any passwords or keys and try again." }),
        _ => controller.NotFound()
    };
}

/// <summary>Stores feedback. The caller has checked that the user may see the response.</summary>
public sealed class AiFeedbackService(ResolveItDbContext db, RedactionService redaction, IAuditLogService audit)
{
    public async Task<Dictionary<Guid, AiFeedbackItem>> GetAsync(string userId, IReadOnlyCollection<Guid> responseIds, CancellationToken cancellationToken) =>
        await db.AIFeedback.AsNoTracking().Where(item => item.UserId == userId && responseIds.Contains(item.ResponseId))
            .ToDictionaryAsync(item => item.ResponseId, item => new AiFeedbackItem(item.FeedbackType, item.Comments), cancellationToken);

    public async Task<FeedbackOutcome> SaveAsync(string userId, AiResponseType responseType, Guid responseId, AiFeedbackRequest request, CancellationToken cancellationToken)
    {
        string? comments = null;
        if (!string.IsNullOrWhiteSpace(request.Comments))
        {
            var safe = (await redaction.GetRedactorAsync(cancellationToken)).Redact(request.Comments.Trim());
            if (!safe.IsTrusted) return FeedbackOutcome.SensitiveComment;
            // Placeholders can make the text longer.
            comments = safe.Text.Length <= 2000 ? safe.Text : safe.Text[..2000];
        }
        var feedback = await db.AIFeedback.FirstOrDefaultAsync(item => item.ResponseId == responseId && item.UserId == userId, cancellationToken);
        if (feedback is null) db.Add(feedback = new AiFeedback { UserId = userId, ResponseId = responseId, ResponseType = responseType, CreatedAtUtc = DateTime.UtcNow });
        feedback.FeedbackType = request.FeedbackType!.Value;
        feedback.Comments = comments;
        // The comment itself does not belong in the audit history.
        audit.Record(userId, "AI response rated", $"AI {responseType}", responseId.ToString(), $"Type: {feedback.FeedbackType}; comment: {(comments is null ? "no" : "yes")}", DateTime.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return FeedbackOutcome.Saved;
    }
}
