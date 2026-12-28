using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ResolveIT.Infrastructure.Protection;

/// <summary>Removed counts what was replaced, by type. When IsTrusted is false, Text is empty and nothing may be sent.</summary>
public sealed record RedactionResult(string Text, IReadOnlyDictionary<string, int> Removed, bool IsTrusted, string? Problem = null);

/// <summary>
/// Removes secrets and personal data with patterns, checksums, a randomness test and the user directory, then checks its own output.
/// This lowers the risk but cannot guarantee that nothing sensitive is left. When the check finds something, the text is withheld.
/// </summary>
public sealed partial class TextRedactor
{
    private const int MaxLength = 50_000;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(500);
    private readonly List<Detector> _detectors;
    private readonly IReadOnlyList<string> _names;

    public TextRedactor(RedactionOptions options, IReadOnlyList<string> names)
    {
        _names = options.RedactNames ? names : [];
        _detectors =
        [
            // The company's own patterns come first, so a general pattern cannot hide part of a match.
            .. options.CustomPatterns.Select(item => new Detector(item.Name, new Regex(item.Pattern, RegexOptions.IgnoreCase, Timeout))),
            new("private key", PrivateKey()),
            new("connection secret", ConnectionUserInfo(), "$1[connection secret removed]@"),
            // First, because the next one would take "changed" in "password was changed to ..." for the password.
            new("password", ChangedPassword(), "$1[password removed]"),
            new("password", LabelledPassword(), "$1[password removed]"),
            new("password", UnlabelledPassword(), "$1[password removed]"),
            new("password", LoginPair(), "$1[password removed]"),
            new("access key", LabelledKey(), "$1[access key removed]"),
            new("access key", UrlSecret(), "$1[access key removed]"),
            new("access token", KnownToken()),
            new("email", Email()),
            new("card number", CardNumber(), Accept: PassesLuhn),
            new("identity number", IdentityNumber()),
            new("phone", Phone()),
            new("possible secret", LongToken(), Accept: LooksRandom)
        ];
        if (options.RedactIpAddresses) _detectors.Add(new("IP address", IpAddress()));
        PolicyVersion = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n',
            _detectors.Select(item => $"{item.Name}|{item.Pattern}|{item.Replacement}").Append(options.RedactNames.ToString())))))[..12];
    }

    /// <summary>Changes when the rules change, so that indexed text can be processed again.</summary>
    public string PolicyVersion { get; }

    /// <summary>Everything this instance removed so far, by kind.</summary>
    public SortedSet<string> RemovedKinds { get; } = new(StringComparer.Ordinal);
    public int WithheldTexts { get; private set; }
    public bool Checked { get; private set; }

    /// <param name="strict">For work notes: also withholds text in which a credential seems to be mentioned in an unknown form.</param>
    public RedactionResult Redact(string text, bool strict = false)
    {
        Checked = true;
        var removed = new SortedDictionary<string, int>(StringComparer.Ordinal);
        if (text.Length > MaxLength) return Withhold("The text is too long to check.");
        try
        {
            // Look-alike characters and invisible characters could hide a secret from the patterns.
            text = Invisible().Replace(text.Normalize(NormalizationForm.FormKC), string.Empty);
            foreach (var detector in _detectors)
                text = detector.Pattern.Replace(text, match =>
                {
                    if (!detector.Accept(match.Value)) return match.Value;
                    Count(detector.Name);
                    return match.Result(detector.Replacement ?? $"[{detector.Name} removed]");
                });
            foreach (var name in _names.Where(name => text.Contains(name, StringComparison.OrdinalIgnoreCase)))
                text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(name)}(?!\w)", _ => { Count("name"); return "[name removed]"; },
                    RegexOptions.IgnoreCase, Timeout);

            // Check the result as if it were new text. The patterns skip the placeholders.
            if (_detectors.Any(detector => detector.Pattern.Matches(text).Any(match => detector.Accept(match.Value))))
                return Withhold("Something sensitive was still found after redaction.");
            if (strict && Placeholder().Replace(text, " ").Split('\n').Any(line => CredentialWord().IsMatch(line) && MixedToken().IsMatch(line)))
                return Withhold("A credential may be mentioned in an unknown form.");
            return new(text, removed, true);
        }
        catch (RegexMatchTimeoutException) { return Withhold("The text could not be checked in time."); }
        catch (ArgumentException) { return Withhold("The text contains invalid characters."); }

        void Count(string name)
        {
            removed[name] = removed.GetValueOrDefault(name) + 1;
            RemovedKinds.Add(name);
        }
        RedactionResult Withhold(string problem)
        {
            WithheldTexts++;
            return new(string.Empty, removed, false, problem);
        }
    }

    private sealed record Detector(string Name, Regex Pattern, string? Replacement = null, Func<string, bool>? Accept = null)
    {
        public Func<string, bool> Accept { get; } = Accept ?? (_ => true);
    }

    private static bool PassesLuhn(string value)
    {
        var digits = value.Where(char.IsAsciiDigit).Select(digit => digit - '0').Reverse().ToArray();
        return digits.Length is >= 13 and <= 19 &&
            digits.Select((digit, index) => index % 2 == 0 ? digit : digit * 2 > 9 ? digit * 2 - 9 : digit * 2).Sum() % 10 == 0;
    }

    /// <summary>Generated keys are long, mix character types, and hardly repeat characters.</summary>
    private static bool LooksRandom(string value)
    {
        if (value.Length >= 32 && value.All(char.IsAsciiHexDigit)) return true;
        if (!value.Any(char.IsAsciiDigit) || !value.Any(char.IsAsciiLetterLower) || !value.Any(char.IsAsciiLetterUpper)) return false;
        return value.GroupBy(item => item).Sum(group => -(double)group.Count() / value.Length * Math.Log2((double)group.Count() / value.Length)) >= 3.5;
    }

    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase;
    private const string Value = @"(?!\[[\w ]+ removed\])(?:""[^""\n]*""|'[^'\n]*'|[^\s,;]+)";
    // "password: x", "password": "x", "password -> x", and "password for the VPN is x".
    private const string Separator = @"(?:\s+(?:for|of|to|on)\s+[^\n:=]{1,40}?)?[""']?\s*(?::=|[:=]|[=-]>|\bis\b|\bwas\b|\s-\s)\s*";
    private const string PasswordWord = @"(?:password|passwd|passcode|pwd|pw|pass|passphrase|pin|otp|p@ssw\w+|kennwort|passwort)";

    [GeneratedRegex(@"[\p{Cf}\p{Cc}-[\r\n\t]]", RegexOptions.None, 500)] private static partial Regex Invisible();
    [GeneratedRegex(@"\[[\w ]+ removed\]", RegexOptions.None, 500)] private static partial Regex Placeholder();
    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?(?:-----END [A-Z ]*PRIVATE KEY-----|\z)", RegexOptions.Singleline, 500)] private static partial Regex PrivateKey();
    [GeneratedRegex(@"(\b[a-z][a-z0-9+.-]*://[^\s:/@]*:)(?!\[)[^\s@]+@", IgnoreCase, 500)] private static partial Regex ConnectionUserInfo();
    [GeneratedRegex(@"((?<![a-z])" + PasswordWord + @"(?![a-z])" + Separator + ")" + Value, IgnoreCase, 500)] private static partial Regex LabelledPassword();
    [GeneratedRegex(@"((?<![a-z])" + PasswordWord + @"(?![a-z])[^\n.;]{0,40}?\b(?:changed|reset|set|updated|switched)\s+(?:back\s+)?(?:to|as)[:=]?\s)\s*" + Value, IgnoreCase, 500)] private static partial Regex ChangedPassword();
    // "password Winter2026": no separator, but it looks like a password.
    [GeneratedRegex(@"((?<![a-z])(?:" + PasswordWord + @"|(?:api|access|account)[ _-]?key|token)\s)\s*(?=\S*\d)(?=\S*[A-Za-z!@#$%^&*])\S{5,}", IgnoreCase, 500)] private static partial Regex UnlabelledPassword();
    // admin/Secret1, curl -u name:secret, and net use /user:name secret.
    [GeneratedRegex(@"((?<![\w/\\.])(?:admin|administrator|root|sa|svc\w*)\s?[/:]\s?(?=\S*\d)|\s-u\s+[^\s:]+:|/user:\S+\s+)(?!\[)[^\s,;]{5,}", IgnoreCase, 500)] private static partial Regex LoginPair();
    [GeneratedRegex(@"(\b(?:(?:client|app|shared|webhook)?[ _-]?secret|(?:api|access|account|shared[ _-]?access|encryption|subscription|license)[ _-]?key|sharedaccesssignature|(?:access|refresh|auth|api|bearer|session|id)?[ _-]?token|credentials?)\b" + Separator + ")" + Value, IgnoreCase, 500)] private static partial Regex LabelledKey();
    [GeneratedRegex(@"([?&](?:sig|signature|token|access_token|key|api_key|apikey|code|secret)=)(?!\[)[^\s&#]+", IgnoreCase, 500)] private static partial Regex UrlSecret();
    [GeneratedRegex(@"\beyJ[\w-]+\.[\w-]+(?:\.[\w-]*)?|\bsk-[\w-]{16,}|\bgh[pousr]_\w{20,}|\bgithub_pat_\w{20,}|\bglpat-[\w-]{16,}|\bA(?:KIA|SIA)[0-9A-Z]{16}\b|\bAIza[\w-]{30,}|\bxox[a-z]-[\w-]{10,}|(?<=\b(?:Bearer|Basic)\s)(?!\[)[\w.~+/-]{12,}=*", RegexOptions.None, 500)] private static partial Regex KnownToken();
    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+", RegexOptions.None, 500)] private static partial Regex Email();
    [GeneratedRegex(@"(?<![\w.-])\d(?:[ -]?\d){12,18}(?![\w-])", RegexOptions.None, 500)] private static partial Regex CardNumber();
    // Aadhaar, PAN (India) and social security numbers (US).
    [GeneratedRegex(@"(?<![\w-])(?:\d{4}([ -])\d{4}\1\d{4}|[A-Z]{5}\d{4}[A-Z]|\d{3}-\d{2}-\d{4})(?![\w-])", RegexOptions.None, 500)] private static partial Regex IdentityNumber();
    // Needs a + or separators, so ticket numbers, error codes, IP addresses and dates are kept.
    [GeneratedRegex(@"(?<![\w.:-])(?:\+\d{1,3}[ -]?(?:\(?\d{2,5}\)?[ -]?){2,4}\d{0,4}|\(?\d{3,5}\)?[ -]\d{3}[ -]\d{3,4}|[6-9]\d{4}[ -]?\d{5})(?![\w:-])", RegexOptions.None, 500)] private static partial Regex Phone();
    [GeneratedRegex(@"(?<![\w+/=-])[A-Za-z0-9+/_=-]{20,}(?![\w+/=-])", RegexOptions.None, 500)] private static partial Regex LongToken();
    [GeneratedRegex(@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])", RegexOptions.None, 500)] private static partial Regex IpAddress();
    [GeneratedRegex(@"\b(?:password|passwd|passcode|pwd|passphrase|pin|otp|secret|credentials?|token|api[ _-]?key|login)\b", IgnoreCase, 500)] private static partial Regex CredentialWord();
    // Letters together with digits or symbols, as in most passwords.
    [GeneratedRegex(@"(?<!\S)(?=\S*[A-Za-z])(?=\S*[\d!@#$%^&*])\S{6,}", RegexOptions.None, 500)] private static partial Regex MixedToken();
}
