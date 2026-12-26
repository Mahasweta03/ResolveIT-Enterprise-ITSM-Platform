using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ResolveIT.Application.Services;

namespace ResolveIT.Infrastructure.Ai;

public sealed class AiServiceClient(HttpClient http, IOptions<AiServiceOptions> options, ILogger<AiServiceClient> logger)
    : IAiServiceClient
{
    public const string ApiKeyHeader = "X-API-Key";
    private const string RequestIdHeader = "X-Request-ID";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public Task<AiSystemStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        SendAsync<AiSystemStatus>(HttpMethod.Get, "api/v1/system/status", cancellationToken);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled) throw new AiServiceException(AiServiceFailure.Disabled);

        // Reusing the current trace ID links this API's logs to the AI service's logs.
        var requestId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(RequestIdHeader, requestId);
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            logger.LogInformation("AI service {Method} {Path} returned {StatusCode} in {ElapsedMs:0} ms ({RequestId})",
                method, path, (int)response.StatusCode, Stopwatch.GetElapsedTime(started).TotalMilliseconds, requestId);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new AiServiceException(AiServiceFailure.Unauthorized);
            if (!response.IsSuccessStatusCode)
                throw new AiServiceException(AiServiceFailure.InvalidResponse);
            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
                ?? throw new AiServiceException(AiServiceFailure.InvalidResponse);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or NotSupportedException ||
            (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // A cancellation the caller did not ask for is HttpClient's own timeout.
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
}
