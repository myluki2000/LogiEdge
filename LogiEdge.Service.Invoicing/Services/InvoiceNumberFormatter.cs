using System.Text.RegularExpressions;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Formats invoice numbers from the settings numbering pattern, e.g. "RE-{yyyy}-####".
/// Supported date placeholders: {yyyy}, {yy}, {MM}. The first run of '#' characters becomes
/// the zero-padded sequence part (width = length of the run); patterns without '#' simply
/// omit the sequence.
/// </summary>
public static class InvoiceNumberFormatter
{
    private static readonly string[] KnownPlaceholders = ["{yyyy}", "{yy}", "{MM}"];

    public static string Format(string pattern, long sequence, DateTime issueDateUtc)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            throw new ArgumentException("Numbering pattern must not be empty.", nameof(pattern));

        string result = pattern
            .Replace("{yyyy}", issueDateUtc.ToString("yyyy"))
            .Replace("{yy}", issueDateUtc.ToString("yy"))
            .Replace("{MM}", issueDateUtc.ToString("MM"));

        Match match = Regex.Match(result, @"#+");
        if (match.Success)
        {
            int width = match.Value.Length;
            result = result.Remove(match.Index, width).Insert(match.Index, sequence.ToString($"D{width}"));
        }

        return result;
    }

    /// <summary>
    /// True if the pattern carries a year placeholder ({yyyy} or {yy}). Only such patterns may
    /// drive the yearly sequence reset in <see cref="InvoiceIssuingService.ResolveNextSequence"/>:
    /// the year inside the number is what makes the yearly replay of the sequence suffix safe.
    /// {MM} alone does NOT count — there is no monthly reset in the model (audit M1).
    /// </summary>
    public static bool HasYearPlaceholder(string pattern) =>
        pattern.Contains("{yyyy}", StringComparison.Ordinal)
        || pattern.Contains("{yy}", StringComparison.Ordinal);

    /// <summary>
    /// Validates a numbering pattern on the settings-write path (audit M1): non-empty, only the
    /// known placeholders {yyyy}/{yy}/{MM} (no unknown or malformed {...} tokens), and exactly
    /// one run of '#' characters — the sequence part. A second '#' run would be emitted literally
    /// by <see cref="Format"/> (the L2 footgun), so it is rejected here.
    /// </summary>
    public static void Validate(string pattern, string paramName)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            throw new ArgumentException("Numbering pattern must not be empty.", paramName);

        string withoutKnownTokens = Regex.Replace(pattern, @"\{(?:yyyy|yy|MM)\}", string.Empty);
        if (withoutKnownTokens.Contains('{') || withoutKnownTokens.Contains('}'))
            throw new ArgumentException(
                $"Numbering pattern '{pattern}' contains an unknown or malformed placeholder. " +
                $"Allowed placeholders: {string.Join(", ", KnownPlaceholders)}.",
                paramName);

        if (Regex.Matches(pattern, "#+").Count != 1)
            throw new ArgumentException(
                $"Numbering pattern '{pattern}' must contain exactly one run of '#' characters " +
                "(the zero-padded sequence part).",
                paramName);
    }
}
