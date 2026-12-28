using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace ResolveIT.Api.Services;

/// <summary>Two people changed the same record at the same moment. Nothing of the second change was saved.</summary>
public sealed class ConcurrentChangeFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not DbUpdateConcurrencyException) return;
        context.Result = new ConflictObjectResult(new { message = "Someone else changed this incident at the same time. Reload it and try again." });
        context.ExceptionHandled = true;
    }
}
