using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ResolveIT.Infrastructure.Data;

namespace ResolveIT.Infrastructure.Protection;

/// <summary>Gives a redactor that knows the current names in the user directory. All ticket text sent to OpenAI must pass through it.</summary>
public sealed class RedactionService(ResolveItDbContext db, IOptions<RedactionOptions> options)
{
    private TextRedactor? _redactor;

    /// <summary>What was removed for this request, or null when nothing was checked. Says only the kinds of data.</summary>
    public string? Summary => _redactor is not { Checked: true } redactor ? null
        : $"redacted: {(redactor.RemovedKinds.Count == 0 ? "nothing" : string.Join(", ", redactor.RemovedKinds))}" +
          (redactor.WithheldTexts == 0 ? string.Empty : $"; texts withheld: {redactor.WithheldTexts}");

    public async Task<TextRedactor> GetRedactorAsync(CancellationToken cancellationToken) => _redactor ??= new TextRedactor(options.Value,
        !options.Value.RedactNames ? [] : (await db.Users.AsNoTracking().Select(user => user.DisplayName).ToListAsync(cancellationToken))
            // One-word names are skipped: they are often ordinary words, such as "Admin".
            .Select(name => name.Trim()).Where(name => name.Contains(' ')).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(name => name.Length).ToList());

    /// <summary>For logs and the audit history. Says what kind of data was removed, never the data itself.</summary>
    public static string Describe(IEnumerable<RedactionResult> results)
    {
        var list = results.ToList();
        var removed = list.SelectMany(result => result.Removed).GroupBy(item => item.Key).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"{group.Key} {group.Sum(item => item.Value)}").ToList();
        return $"removed: {(removed.Count == 0 ? "nothing" : string.Join(", ", removed))}; withheld: {list.Count(result => !result.IsTrusted)}";
    }
}
