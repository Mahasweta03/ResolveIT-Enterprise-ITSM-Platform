using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ResolveIT.Application.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;

namespace ResolveIT.Infrastructure.Ai;

public sealed class AiServiceClient(HttpClient http, IOptions<AiServiceOptions> options, ILogger<AiServiceClient> logger,
    IAiMetricsRecorder? metrics = null)
    : IAiServiceClient
{
    public const string ApiKeyHeader = "X-API-Key";
    private const string RequestIdHeader = "X-Request-ID", UsageHeader = "X-AI-Usage";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public Task<AiSystemStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        SendAsync<AiSystemStatus>(HttpMethod.Get, "api/v1/system/status", null, options.Value.TimeoutSeconds, null, cancellationToken);

    public Task<ExtractedDocument> ExtractDocumentAsync(Stream content, KnowledgeFileType fileType,
        CancellationToken cancellationToken = default) =>
        SendAsync<ExtractedDocument>(HttpMethod.Post,
            $"api/v1/documents/extract?file_type={fileType.ToString().ToLowerInvariant()}",
            new StreamContent(content) { Headers = { ContentType = new("application/octet-stream") } },
            options.Value.ProcessingTimeoutSeconds, AiOperations.Extract, cancellationToken);

    public Task<IndexedDocument> IndexDocumentAsync(Guid documentId, IndexDocumentRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<IndexedDocument>(HttpMethod.Put, $"api/v1/index/documents/{documentId}",
            JsonContent.Create(request, options: Json), options.Value.ProcessingTimeoutSeconds, AiOperations.Index, cancellationToken);

    public Task DeleteIndexedDocumentAsync(Guid documentId, CancellationToken cancellationToken = default) =>
        SendAsync<object?>(HttpMethod.Delete, $"api/v1/index/documents/{documentId}", null,
            options.Value.TimeoutSeconds, AiOperations.DeleteIndex, cancellationToken);

    public Task<IndexSummary> GetIndexSummaryAsync(CancellationToken cancellationToken = default) =>
        SendAsync<IndexSummary>(HttpMethod.Get, "api/v1/index/documents", null, options.Value.TimeoutSeconds, AiOperations.CheckIndex, cancellationToken);

    public async Task<IReadOnlyList<VectorSearchHit>> SearchIndexAsync(VectorSearchRequest request,
        CancellationToken cancellationToken = default) =>
        (await SendAsync<SearchBody>(HttpMethod.Post, "api/v1/index/search", JsonContent.Create(request, options: Json),
            options.Value.TimeoutSeconds, AiOperations.Search, cancellationToken)).Hits;

    public Task<AnswerResult> AnswerAsync(AnswerRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<AnswerResult>(HttpMethod.Post, "api/v1/rag/answer", JsonContent.Create(request, options: Json),
            options.Value.ProcessingTimeoutSeconds, AiOperations.Answer, cancellationToken);

    public Task<UnderstoodQuestion> UnderstandAsync(UnderstandRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<UnderstoodQuestion>(HttpMethod.Post, "api/v1/rag/understand", JsonContent.Create(request, options: Json),
            options.Value.ProcessingTimeoutSeconds, AiOperations.Understand, cancellationToken);

    public Task<MetricsSummary> SummarizeAsync(SummarizeRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<MetricsSummary>(HttpMethod.Post, "api/v1/rag/summarize", JsonContent.Create(request, options: Json),
            options.Value.ProcessingTimeoutSeconds, AiOperations.Summarize, cancellationToken);

    public Task<InvestigationResult> InvestigateAsync(InvestigateRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<InvestigationResult>(HttpMethod.Post, "api/v1/rag/investigate", JsonContent.Create(request, options: Json),
            options.Value.ProcessingTimeoutSeconds, AiOperations.Investigate, cancellationToken);

    /// <param name="operation">The name in the metrics, or null for calls that are not measured.</param>
    private async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent? content, int timeoutSeconds, string? operation,
        CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled) throw new AiServiceException(AiServiceFailure.Disabled);

        // Reusing the current trace ID links this API's logs to the AI service's logs.
        var requestId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        if (metrics is null || operation is null) return await SendCoreAsync<T>(method, path, content, timeoutSeconds, requestId, null, cancellationToken);
        var metric = new AiRequestMetric { CreatedAtUtc = DateTime.UtcNow, CorrelationId = requestId, Operation = operation };
        var started = Stopwatch.GetTimestamp();
        try { return await SendCoreAsync<T>(method, path, content, timeoutSeconds, requestId, metric, cancellationToken); }
        catch (AiServiceException error) { metric.Failure = error.Failure.ToString(); throw; }
        finally
        {
            metric.DurationMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            // A request that the user gave up says nothing about speed or failures.
            if (!cancellationToken.IsCancellationRequested) await metrics.RecordAsync(metric);
        }
    }

    private static void ReadUsage(HttpResponseMessage response, AiRequestMetric? metric)
    {
        if (metric is null || !response.Headers.TryGetValues(UsageHeader, out var values)) return;
        try
        {
            if (JsonSerializer.Deserialize<UsageBody>(values.First(), Json) is not { } usage) return;
            (metric.EmbeddingMs, metric.EmbeddingTokens, metric.VectorSearchMs) = (usage.EmbeddingMs, usage.EmbeddingTokens, usage.VectorSearchMs);
            (metric.LanguageModelMs, metric.LanguageModelCalls, metric.InputTokens, metric.OutputTokens) =
                (usage.LanguageModelMs, usage.LanguageModelCalls, usage.InputTokens, usage.OutputTokens);
        }
        catch (JsonException) { } // Missing numbers must not make the answer fail.
    }

    private async Task<T> SendCoreAsync<T>(HttpMethod method, string path, HttpContent? content, int timeoutSeconds, string requestId,
        AiRequestMetric? metric, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add(RequestIdHeader, requestId);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            ReadUsage(response, metric);
            logger.LogInformation("AI service {Method} {Path} returned {StatusCode} in {ElapsedMs:0} ms ({RequestId})",
                method, path, (int)response.StatusCode, Stopwatch.GetElapsedTime(started).TotalMilliseconds, requestId);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new AiServiceException(AiServiceFailure.Unauthorized);
            if (response.StatusCode is HttpStatusCode.UnprocessableEntity or HttpStatusCode.ServiceUnavailable)
            {
                var body = await response.Content.ReadFromJsonAsync<ErrorBody>(Json, timeout.Token);
                if (body?.Error == "document_error")
                    throw new AiServiceException(AiServiceFailure.DocumentRejected, userMessage: body.Message);
                if (body?.Error == "dependency_error")
                    throw new AiServiceException(AiServiceFailure.DependencyUnavailable, userMessage: body.Message);
            }
            if (!response.IsSuccessStatusCode)
                throw new AiServiceException(AiServiceFailure.InvalidResponse);
            if (response.StatusCode == HttpStatusCode.NoContent) return default!;
            return await response.Content.ReadFromJsonAsync<T>(Json, timeout.Token)
                ?? throw new AiServiceException(AiServiceFailure.InvalidResponse);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or NotSupportedException ||
            (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // A cancellation the caller did not ask for is the timeout above.
            var failure = error switch
            {
                OperationCanceledException => AiServiceFailure.TimedOut,
                HttpRequestException => AiServiceFailure.Unreachable,
                _ => AiServiceFailure.InvalidResponse
            };
            logger.LogWarning(error, "AI service {Method} {Path} failed: {Failure} ({RequestId})", method, path, failure, requestId);
            throw new AiServiceException(failure, error);
        }
    }

    private sealed record SearchBody(IReadOnlyList<VectorSearchHit> Hits);
    private sealed record UsageBody(int EmbeddingMs, int EmbeddingTokens, int VectorSearchMs, int LanguageModelMs, int LanguageModelCalls, int InputTokens, int OutputTokens);
    private sealed record ErrorBody(string? Error, string? Message);
}
