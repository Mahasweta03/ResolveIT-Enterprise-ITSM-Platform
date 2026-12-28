using System.Text.RegularExpressions;

namespace ResolveIT.Api.Services;

/// <summary>
/// Groups short texts that use mostly the same words. It is a fixed rule without AI: the same input always gives the same groups.
/// </summary>
public static partial class TextGrouper
{
    private static readonly HashSet<string> Common = ["the", "a", "an", "of", "to", "in", "on", "at", "for", "and", "or", "is", "was", "are", "were",
        "it", "its", "with", "by", "from", "that", "this", "did", "not", "no", "so", "because", "after", "when", "has", "had", "have", "be", "been"];

    /// <summary>
    /// Items keep their order, so put the most important first. A text joins the first group whose first text shares at least
    /// <paramref name="threshold"/> of all words of both. Comparing with the first text only stops groups from drifting.
    /// </summary>
    public static List<List<T>> Group<T>(IEnumerable<T> items, Func<T, string?> text, double threshold, Func<T, string>? partition = null, Func<T, string?>? ignore = null)
    {
        var groups = new List<(string Partition, HashSet<string> Words, List<T> Items)>();
        foreach (var item in items)
        {
            var words = Words(text(item), ignore?.Invoke(item));
            if (words.Count == 0) continue;
            var key = partition?.Invoke(item) ?? string.Empty;
            var match = groups.Find(group => group.Partition == key && Overlap(group.Words, words) >= threshold).Items;
            if (match is null) groups.Add((key, words, [item]));
            else match.Add(item);
        }
        return groups.Select(group => group.Items).ToList();
    }

    private static double Overlap(HashSet<string> first, HashSet<string> second)
    {
        if (Math.Min(first.Count, second.Count) < Math.Max(first.Count, second.Count) * 0.3) return 0;
        var shared = second.Count(first.Contains);
        return (double)shared / (first.Count + second.Count - shared);
    }

    private static HashSet<string> Words(string? text, string? ignore)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        if (!string.IsNullOrWhiteSpace(ignore)) text = text.Replace(ignore, " ", StringComparison.OrdinalIgnoreCase);
        var words = Word().Matches(text.Length <= 1000 ? text : text[..1000]).Select(match => match.Value.ToLowerInvariant()).ToHashSet();
        if (words.Any(word => !Common.Contains(word))) words.ExceptWith(Common);
        return words;
    }

    // Words, and numbers of 3 to 5 digits such as error codes. Longer numbers are usually identifiers that differ each time.
    [GeneratedRegex(@"\p{L}+|(?<!\d)\d{3,5}(?!\d)")]
    private static partial Regex Word();
}
