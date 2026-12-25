using LogiEdge.Shared;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Generator input for the default ZUGFeRD invoice template. The shape is defined by the
/// header comment of .notes/erechnung/default-invoice-template.html (source of truth); the
/// template renders client-side from the injected `data` JSON, so property names serialize
/// to camelCase (see InvoiceIssuingService). All amounts are signed per the calculation
/// sign convention in Calculation/Contracts.cs.
/// </summary>
public class InvoicePrintModel : IDocumentGeneratorInput
{
    /// <summary>"Invoice", "CreditNote" or "Correction".</summary>
    public string Kind { get; set; } = "Invoice";
    public string? Number { get; set; }
    public DateTime? IssueDate { get; set; }
    /// <summary>Service/performance date (Leistungsdatum). Always set for an issued invoice (issue
    /// validation requires it); null in a draft preview whose draft has none yet — the templates then
    /// render an empty placeholder instead of the date.</summary>
    public DateOnly? PerformanceDate { get; set; }
    public string? OrderReference { get; set; }
    public string Currency { get; set; } = "EUR";

    /// <summary>True for a draft preview: no document number is assigned and the render pipeline marks
    /// the PDF as a draft. Templates may use it to say "Entwurf — Nummer folgt".</summary>
    public bool IsPreview { get; set; }

    /// <summary>For credit notes and corrections: the original invoice number (BT-25); rendered in the correction info block (corrections only) when set.</summary>
    public string? OriginalInvoiceNumber { get; set; }
    /// <summary>For corrections: issue date of the referenced original invoice (BT-26); rendered in the correction info block when set.</summary>
    public DateOnly? PrecedingInvoiceIssueDate { get; set; }
    /// <summary>For corrections: reason for the correction; rendered in the correction info block when set.</summary>
    public string? CorrectionReason { get; set; }

    public PrintParty Seller { get; set; } = new();
    public PrintParty Buyer { get; set; } = new();

    public string? Notes { get; set; }
    public string? PaymentTermsText { get; set; }
    /// <summary>Computed payment due date (BT-9): local issue date + <c>PaymentTermsDays</c>; set at
    /// issuing. Null when no payment target is set, the templates then omit the "Fällig am:" line.</summary>
    public DateOnly? DueDate { get; set; }
    public string? PaymentMeansCode { get; set; }
    public string? Iban { get; set; }
    public string? Bic { get; set; }

    public List<PrintLine> Lines { get; set; } = [];
    public List<PrintAdjustment> DocumentAdjustments { get; set; } = [];
    public List<PrintVatCategory> VatCategories { get; set; } = [];
    public PrintTotals Totals { get; set; } = new();

    /// <summary>Per-line net amounts (signed), used by the template to fill the line total cells.</summary>
    public List<PrintLineTotal> LineTotals { get; set; } = [];
}

public class PrintParty
{
    public string Name { get; set; }
    public string Street { get; set; }
    public string? HouseNumber { get; set; }
    public string ZipCode { get; set; }
    public string City { get; set; }
    public string CountryCode { get; set; }
    /// <summary>Display name for <see cref="CountryCode"/> (English, e.g. "Germany"), resolved
    /// server-side via <c>CountryCodes.DisplayName</c> — the templates render client-side and cannot
    /// look the code up themselves (same rationale as <see cref="PrintLine.UnitName"/>). Unknown
    /// codes fall back to the code itself; the raw code stays in the model for custom templates.</summary>
    public string CountryName { get; set; } = "";
    public string? VatId { get; set; }
}

public class PrintLine
{
    public int Position { get; set; }
    public string Description { get; set; }
    public string? Detail { get; set; }
    /// <summary>Optional line-level performance date (Leistungsdatum); rendered in the description cell when set.</summary>
    public DateOnly? PerformanceDate { get; set; }
    public decimal Quantity { get; set; }
    public string UnitCode { get; set; } = "H87";
    /// <summary>Unit name to render next to the quantity (e.g. "1.000 Meter"); resolved server-side from
    /// <see cref="UnitCode"/> via <c>MeasureUnits</c>, since the templates render client-side and cannot
    /// look the code up themselves. German, matching the bundled templates' labels; the raw code stays
    /// in the model so existing/custom templates that still show it keep working.</summary>
    public string UnitName { get; set; } = "";
    public decimal NetUnitPrice { get; set; }
    public decimal VatRate { get; set; }
    /// <summary>EN16931 VAT category code of the line's rate (e.g. "S", "G"); rendered in
    /// parenthesis behind the rate (e.g. "19 % (S)") by the bundled templates. Templates guard on
    /// truthiness, so old injected data without the field just renders the rate as before.</summary>
    public string VatCategoryCode { get; set; } = "";
    public List<PrintAdjustment> Adjustments { get; set; } = [];
}

public class PrintAdjustment
{
    /// <summary>Signed amount (positive = charge, negative = allowance). XOR Percent; templates derive the label from the sign.</summary>
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    public string Reason { get; set; }

    /// <summary>Signed contribution to the line's tax basis (negative = allowance, positive =
    /// charge — the display-space value, unlike the CII emission's ActualAmount). Line-level only
    /// in the default template.</summary>
    public decimal? ComputedAmount { get; set; }
}

public class PrintVatCategory
{
    /// <summary>EN16931 category code, e.g. "S", "AE".</summary>
    public string Category { get; set; }

    /// <summary>Same code; the default template reads `categoryCode`.</summary>
    public string CategoryCode { get; set; }
    public decimal Rate { get; set; }
    /// <summary>Free-text VAT exemption reason (BT-120) for this category (E/AE/G/K); null for
    /// S/Z/O or when none is set — templates render it under the category's VAT row.</summary>
    public string? ExemptionReason { get; set; }
    public decimal TaxBasis { get; set; }
    public decimal Vat { get; set; }
}

public class PrintTotals
{
    public decimal LineTotal { get; set; }
    public decimal AllowanceTotal { get; set; }
    public decimal ChargeTotal { get; set; }
    public decimal TaxBasisTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal Prepaid { get; set; }
    public decimal DuePayable { get; set; }
}

public class PrintLineTotal
{
    public int Position { get; set; }
    public decimal NetAmount { get; set; }
}
