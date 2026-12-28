using System.Security.Claims;
using System.Threading.RateLimiting;

namespace ResolveIT.Api.Services;

/// <summary>Every question uses the language model's quota or costs money, so each user has a limit.</summary>
public static class AiRateLimit
{
    public const string Policy = "ai";
    /// <summary>An investigation needs several long model calls.</summary>
    public const string InvestigationPolicy = "ai-investigation";

    public static IServiceCollection AddAiRateLimit(this IServiceCollection services) => services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = async (context, cancellationToken) => await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many AI requests. Wait a minute and try again." }, cancellationToken);
        options.AddPolicy(Policy, context => RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
        options.AddPolicy(InvestigationPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
    });
}
