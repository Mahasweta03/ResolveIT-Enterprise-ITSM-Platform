namespace ResolveIT.Infrastructure.Ai;

public sealed class AiServiceOptions
{
    public const string SectionName = "AiService";

    public bool Enabled { get; set; }
    public string BaseUrl { get; set; } = "http://localhost:8000";
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 30;
    /// <summary>Extracting text from a large document takes longer than other calls.</summary>
    public int ProcessingTimeoutSeconds { get; set; } = 180;

    /// <summary>A disabled service needs no configuration, so existing installations keep starting.</summary>
    public bool IsValid() => !Enabled ||
        (Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) &&
         (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
         ApiKey.Length >= 32 && TimeoutSeconds is >= 1 and <= 300 &&
         ProcessingTimeoutSeconds is >= 1 and <= 1800);
}
