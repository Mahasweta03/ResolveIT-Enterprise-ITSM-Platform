using Microsoft.Extensions.Options;
using ResolveIT.Infrastructure.Ai;
using ResolveIT.Infrastructure.Knowledge;

namespace ResolveIT.Api.Services;

/// <summary>Extracts text from uploaded documents, then keeps the vector index up to date.</summary>
public sealed class KnowledgeProcessingWorker(IServiceScopeFactory scopes, IOptions<AiServiceOptions> options,
    ILogger<KnowledgeProcessingWorker> logger) : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan ReconcileInterval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("The AI service is disabled. Uploaded documents stay queued until it is enabled.");
            return;
        }
        var recover = true;
        var nextReconcile = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = IdleDelay;
            try
            {
                using var scope = scopes.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<KnowledgeDocumentProcessor>();
                if (recover) await processor.RecoverInterruptedAsync(stoppingToken);
                recover = false;
                var indexer = scope.ServiceProvider.GetRequiredService<KnowledgeIndexer>();
                if (DateTime.UtcNow >= nextReconcile)
                    nextReconcile = DateTime.UtcNow + (await indexer.ReconcileAsync(stoppingToken) ? ReconcileInterval : RetryDelay);
                var outcome = await processor.ProcessNextAsync(stoppingToken);
                if (outcome == ProcessingOutcome.NothingQueued) outcome = await indexer.IndexNextAsync(stoppingToken);
                if (outcome == ProcessingOutcome.NothingQueued)
                    outcome = await scope.ServiceProvider.GetRequiredService<RecordIndexer>().IndexNextAsync(stoppingToken);
                delay = outcome switch
                {
                    ProcessingOutcome.Processed => TimeSpan.Zero,
                    ProcessingOutcome.RetryLater => RetryDelay,
                    _ => IdleDelay
                };
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                logger.LogError(exception, "Document processing failed; it will retry.");
                recover = true;
                delay = RetryDelay;
            }
            try { await Task.Delay(delay, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
