using System.Text.RegularExpressions;

namespace ResolveIT.Infrastructure.Protection;

public sealed class RedactionOptions
{
    public const string SectionName = "Redaction";

    /// <summary>Removes the full names of everyone in the user directory.</summary>
    public bool RedactNames { get; set; } = true;
    /// <summary>Off by default, because addresses are often needed to diagnose a network incident.</summary>
    public bool RedactIpAddresses { get; set; }
    /// <summary>AI features that may use internal work notes. Staff must still ask for them each time.</summary>
    public List<string> WorkNoteFeatures { get; set; } = [];
    /// <summary>Extra patterns for this company, such as customer numbers or project names.</summary>
    public List<CustomPattern> CustomPatterns { get; set; } = [];

    public sealed class CustomPattern
    {
        public string Name { get; set; } = string.Empty;
        public string Pattern { get; set; } = string.Empty;
    }

    /// <summary>A pattern that does not work must stop the application, not be skipped silently.</summary>
    public bool IsValid() => CustomPatterns.All(item =>
    {
        if (string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.Pattern)) return false;
        try { return !new Regex(item.Pattern, RegexOptions.None, TimeSpan.FromSeconds(1)).IsMatch(string.Empty); }
        catch (Exception error) when (error is ArgumentException or RegexMatchTimeoutException) { return false; }
    });
}
