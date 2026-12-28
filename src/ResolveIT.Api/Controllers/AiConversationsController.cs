using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;

namespace ResolveIT.Api.Controllers;

/// <summary>The signed-in user's own conversations with the knowledge assistant. A conversation of someone else looks like a missing one.</summary>
[ApiController]
[Route("api/ai/conversations")]
[Authorize]
[AiFeature("AI assistant", "AIConversation")]
public sealed class AiConversationsController(AiAuthorizationService authorization, ConversationService conversations) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ConversationListResponse>> List(CancellationToken cancellationToken) =>
        await authorization.GetAccessAsync(User, cancellationToken) is { } access
            ? Ok(await conversations.ListAsync(User, access, cancellationToken)) : Forbid();

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ConversationResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        if (await authorization.GetAccessAsync(User, cancellationToken) is not { } access) return Forbid();
        return await conversations.GetAsync(User, access, id, cancellationToken) is { } conversation ? Ok(conversation) : NotFound();
    }

    /// <summary>Asks the first question of a new conversation.</summary>
    [HttpPost]
    [EnableRateLimiting(AiRateLimit.Policy)]
    public Task<ActionResult<ConversationResponse>> Start(AskRequest request, CancellationToken cancellationToken) => AskAsync(null, request, cancellationToken);

    [HttpPost("{id:guid}/messages")]
    [EnableRateLimiting(AiRateLimit.Policy)]
    public Task<ActionResult<ConversationResponse>> Ask(Guid id, AskRequest request, CancellationToken cancellationToken) => AskAsync(id, request, cancellationToken);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (await authorization.GetAccessAsync(User, cancellationToken) is not { } access) return Forbid();
        return await conversations.DeleteAsync(access, id, cancellationToken) ? NoContent() : NotFound();
    }

    [HttpPut("{id:guid}/messages/{messageId:guid}/feedback")]
    public async Task<IActionResult> Feedback(Guid id, Guid messageId, AiFeedbackRequest request, CancellationToken cancellationToken)
    {
        if (await authorization.GetAccessAsync(User, cancellationToken) is not { } access) return Forbid();
        return this.ToResult(await conversations.SaveFeedbackAsync(User, access, id, messageId, request, cancellationToken));
    }

    private async Task<ActionResult<ConversationResponse>> AskAsync(Guid? id, AskRequest request, CancellationToken cancellationToken)
    {
        var access = await authorization.GetAccessAsync(User, cancellationToken);
        if (access is null || (request.IncludeWorkNotes && !access.WorkNotes)) return Forbid();
        try
        {
            var (outcome, conversation) = await conversations.AskAsync(User, access, id, request, cancellationToken);
            return outcome switch
            {
                AskOutcome.Answered => Ok(conversation),
                AskOutcome.SensitiveQuestion => UnprocessableEntity(new { message = "Your question may contain sensitive data, so it was not sent or saved. Remove any passwords or keys and try again." }),
                AskOutcome.TooLong => Conflict(new { message = "This conversation is full. Start a new one." }),
                _ => NotFound(new { message = "This conversation no longer exists." })
            };
        }
        catch (AiServiceException failure)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = failure.Failure == AiServiceFailure.TimedOut
                ? "The answer took too long. Try again." : "The AI assistant is not available right now." });
        }
    }
}
