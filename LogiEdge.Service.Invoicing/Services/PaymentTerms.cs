using System.Globalization;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Payment-terms rules shared by the settings, invoice and emission paths: the 0..999 range of
/// the payment target (<c>PaymentTermsDays</c>) and the <c>{days}</c> placeholder in the
/// payment-terms text. The placeholder is resolved only at emission (XML BT-20 / print model);
/// the raw text with the placeholder is what the user edits. Issueing fails when the text
/// carries the placeholder but no payment target is set (enforced in ValidateForIssue).
/// </summary>
public static class PaymentTerms
{
    /// <summary>Placeholder in the payment-terms text, replaced with the invoice's PaymentTermsDays at emission.</summary>
    public const string DaysPlaceholder = "{days}";

    /// <summary>True when the text carries the <see cref="DaysPlaceholder"/> placeholder.</summary>
    public static bool ContainsDaysPlaceholder(string? text) =>
        text is not null && text.Contains(DaysPlaceholder, StringComparison.Ordinal);

    /// <summary>
    /// Replaces every <see cref="DaysPlaceholder"/> occurrence with the days value (invariant).
    /// A null text or null days leaves the text untouched — the placeholder then stays visible
    /// as a hint in pre-issue previews.
    /// </summary>
    public static string? ResolveDaysPlaceholder(string? text, int? days) =>
        text is null || days is null
            ? text
            : text.Replace(DaysPlaceholder, days.Value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>Validates the payment target (0..999 days when set; null = no due date) and returns it.</summary>
    public static int? ValidateDays(int? days, string fieldName)
    {
        if (days is < 0 or > 999)
            throw new ArgumentException($"The payment terms days must be between 0 and 999 ({fieldName}).", fieldName);

        return days;
    }
}
