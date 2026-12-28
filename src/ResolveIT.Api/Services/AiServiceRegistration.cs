using Microsoft.Extensions.Options;
using ResolveIT.Application.Services;
using ResolveIT.Infrastructure.Ai;

namespace ResolveIT.Api.Services;

public static class AiServiceRegistration
{
    public static IServiceCollection AddAiService(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiServiceOptions>()
            .Bind(configuration.GetSection(AiServiceOptions.SectionName))
            .Validate(options => options.IsValid(),
                "AiService is enabled but not configured. Set AiService:BaseUrl (http or https), AiService:ApiKey (at least 32 characters) AiService:TimeoutSeconds (1-300) and AiService:ProcessingTimeoutSeconds (1-1800).")
            .ValidateOnStart();
        services.AddSingleton<IAiMetricsRecorder, AiMetricsRecorder>();
        services.AddHttpClient<IAiServiceClient, AiServiceClient>((provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<AiServiceOptions>>().Value;
            if (!options.Enabled) return;
            client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = Timeout.InfiniteTimeSpan; // AiServiceClient sets a limit for each call.
            client.DefaultRequestHeaders.Add(AiServiceClient.ApiKeyHeader, options.ApiKey);
        }).RedactLoggedHeaders([AiServiceClient.ApiKeyHeader]);
        return services;
    }
}
