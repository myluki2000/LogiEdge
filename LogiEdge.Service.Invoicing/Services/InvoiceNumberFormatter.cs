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
}
