namespace ResolveIT.Application.Services;

/// <summary>Calls the internal Python AI service.</summary>
public interface IAiServiceClient
{
    /// <exception cref="AiServiceException">The service is disabled or the call failed.</exception>
    Task<AiSystemStatus> GetStatusAsync(CancellationToken cancellationToken = default);
}

public sealed record AiSystemStatus(string Service, string Version, string Environment, double UptimeSeconds, string Qdrant);

public enum AiServiceFailure { Disabled, Unreachable, TimedOut, Unauthorized, InvalidResponse }

public sealed class AiServiceException(AiServiceFailure failure, Exception? innerException = null)
    : Exception($"AI service call failed: {failure}.", innerException)
{
    public AiServiceFailure Failure { get; } = failure;
}
