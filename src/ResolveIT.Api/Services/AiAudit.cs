using System.Diagnostics;
using System.Security.Claims;
using ResolveIT.Application.Services;
using ResolveIT.Infrastructure.Data;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.Api.Services;

/// <summary>Marks an endpoint of an AI feature. Every signed-in use of it, allowed or not, is written to the audit history.</summary>
/// <param name="resource">What the "id" in the URL belongs to.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AiFeatureAttribute(string name, string resource) : Attribute
{
    public string Name { get; } = name;
    public string Resource { get; } = resource;
}

/// <summary>Collects which records one request gave to the AI. Holds IDs only, never text.</summary>
public sealed class AiAuditContext
{
    private const int MaxListed = 25;
    private readonly HashSet<AiSourceRef> _sources = [];

    /// <summary>The record this request created, when the URL has no ID.</summary>
    public Guid? CreatedId { get; set; }

    public void AddSources(IEnumerable<AiSourceRef> sources) => _sources.UnionWith(sources);

    public string? Describe() => _sources.Count == 0 ? null
        : $"sources: {string.Join(", ", _sources.Take(MaxListed).Select(item => $"{item.Type} {item.SourceId}"))}" +
          (_sources.Count > MaxListed ? $" and {_sources.Count - MaxListed} more" : string.Empty);
}

/// <summary>
/// Writes the audit entry just before the response is sent. This also covers requests that authorization rejects before a controller
/// runs. When the entry cannot be written, the response fails too, so nobody gets an AI result without a trace.
/// </summary>
public sealed class AiAuditMiddleware(RequestDelegate next, ILogger<AiAuditMiddleware> logger)
{
    public const string CorrelationHeader = "X-Correlation-ID";
    public const string Allowed = "Allowed", Denied = "Denied", NotAvailable = "Not available";

    public Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<AiFeatureAttribute>() is { } feature)
            context.Response.OnStarting(() => RecordAsync(context, feature));
        return next(context);
    }

    private async Task RecordAsync(HttpContext context, AiFeatureAttribute feature)
    {
        var correlationId = Activity.Current?.TraceId.ToString();
        if (correlationId is not null) context.Response.Headers[CorrelationHeader] = correlationId;
        var status = context.Response.StatusCode;
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (context.User.Identity?.IsAuthenticated != true || userId is null)
        {
            // Not stored: anyone on the network could fill the table.
            logger.LogWarning("Request without sign-in to AI feature {Feature}: HTTP {Status}", feature.Name, status);
            return;
        }
        var outcome = status switch
        {
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => Denied,
            // A record of someone else looks like a missing one, so the two cannot be told apart here either.
            StatusCodes.Status404NotFound => NotAvailable,
            _ => Allowed
        };
        var route = context.Request.RouteValues;
        var audit = context.RequestServices.GetRequiredService<AiAuditContext>();
        var details = new[]
        {
            $"{context.Request.Method}, HTTP {status}",
            route.TryGetValue("messageId", out var message) ? $"answer: {message}" : null,
            route.TryGetValue("investigationId", out var report) ? $"report: {report}" : null,
            audit.Describe(),
            context.RequestServices.GetRequiredService<RedactionService>().Summary
        };
        // A scope of its own, so that unsaved changes of a failed request are not saved here.
        await using var scope = context.RequestServices.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IAuditLogService>().Record(userId, $"AI access: {feature.Name}", feature.Resource,
            route.TryGetValue("id", out var id) ? $"{id}" : audit.CreatedId?.ToString() ?? "-", string.Join("; ", details.Where(item => item is not null)), DateTime.UtcNow, outcome);
        await scope.ServiceProvider.GetRequiredService<ResolveItDbContext>().SaveChangesAsync();
    }
}
