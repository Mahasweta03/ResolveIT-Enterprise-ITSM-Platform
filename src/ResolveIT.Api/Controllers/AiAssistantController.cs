using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ResolveIT.Api.Services;
using ResolveIT.Application;
using ResolveIT.Application.Services;

namespace ResolveIT.Api.Controllers;

[ApiController]
[Route("api/ai/ask")]
[Authorize]
[EnableRateLimiting(AiRateLimit.Policy)]
[AiFeature("AI question", "AI")]
public sealed class AiAssistantController(AiAuthorizationService authorization, AiAnswerService answers) : ControllerBase
{
    /// <summary>
    /// Answers a question from sources the user may read, with citations. Work notes are used only when a staff member asks for them.
    /// The answer is plain text and must be shown as text, not as HTML.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<AskResponse>> Ask(AskRequest request, CancellationToken cancellationToken)
    {
        var access = await authorization.GetAccessAsync(User, cancellationToken);
        if (access is null || (request.IncludeWorkNotes && !access.WorkNotes)) return Forbid();
        try { return Ok((await answers.AnswerAsync(User, access, request.Question.Trim(), [], request.IncludeWorkNotes, cancellationToken)).Response); }
        catch (AiServiceException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "The AI assistant is not available right now." });
        }
    }
}
