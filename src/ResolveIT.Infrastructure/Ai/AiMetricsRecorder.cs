using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ResolveIT.Domain.Entities;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Ai;

public static class AiOperations
{
    public const string Understand = "Understand question", Answer = "Answer", Search = "Search", Investigate = "Investigation",
        Summarize = "Summary", Extract = "Extract document", Index = "Index", DeleteIndex = "Remove from index", CheckIndex = "Check index";
}

public interface IAiMetricsRecorder
{
    Task RecordAsync(AiRequestMetric metric);
}

/// <summary>Saves metrics apart from the caller's own changes. A failure here must never break an AI feature.</summary>
public sealed class AiMetricsRecorder(IServiceScopeFactory scopes, ILogger<AiMetricsRecorder> logger) : IAiMetricsRecorder
{
    public async Task RecordAsync(AiRequestMetric metric)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
            db.Add(metric);
            await db.SaveChangesAsync();
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "An AI metric for {Operation} was not saved", metric.Operation);
        }
    }
}
