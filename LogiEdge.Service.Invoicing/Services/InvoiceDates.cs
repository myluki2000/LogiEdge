namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Shared invoice-date helpers. All displayed/emitted invoice dates are the server's LOCAL
/// calendar date; <see cref="Invoice.Data.Invoice.IssuedAtUtc"/> itself stays an exact UTC
/// timestamp for ordering/audit.
/// </summary>
public static class InvoiceDates
{
    /// <summary>
    /// Local calendar date (server time zone) of the invoice's UTC issue timestamp — the date
    /// emitted as BT-2, used as the due-date basis and shown on the print model.
    /// The invoice must already carry an issue timestamp.
    /// </summary>
    public static DateOnly LocalIssueDate(Data.Invoice invoice) =>
        LocalIssueDate(invoice.IssuedAtUtc!.Value);

    /// <summary>Local calendar date of a UTC timestamp in the server's time zone.</summary>
    public static DateOnly LocalIssueDate(DateTime issuedAtUtc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(issuedAtUtc, TimeZoneInfo.Local));
}
