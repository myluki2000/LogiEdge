namespace LogiEdge.Service.Invoicing.Data;

/// <summary>Kind of document. Maps to CII BT-35 invoice type codes 380 (Invoice) / 381 (CreditNote = Gutschrift).</summary>
public enum InvoiceKind
{
    Invoice,
    CreditNote,
}

public enum InvoiceStatus
{
    Draft,
    Issued,
    Voided,
}

public enum AdjustmentType
{
    Allowance,
    Charge,
}

/// <summary>EN16931 VAT category codes (BT-118/BT-225).</summary>
public enum VatCategory
{
    Standard,
    Zero,
    Exempt,
    ReverseCharge,
    /// <summary>G: export outside the EU.</summary>
    Export,
    /// <summary>K: intra-community supply (within the EU).</summary>
    IntraCommunity,
    Other,
}

public static class VatCategoryExtensions
{
    public static string ToCode(this VatCategory category) => category switch
    {
        VatCategory.Standard => "S",
        VatCategory.Zero => "Z",
        VatCategory.Exempt => "E",
        VatCategory.ReverseCharge => "AE",
        VatCategory.Export => "G",
        VatCategory.IntraCommunity => "K",
        VatCategory.Other => "O",
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    public static VatCategory FromCode(string code) => code.ToUpperInvariant() switch
    {
        "S" => VatCategory.Standard,
        "Z" => VatCategory.Zero,
        "E" => VatCategory.Exempt,
        "AE" => VatCategory.ReverseCharge,
        "G" => VatCategory.Export,
        "K" => VatCategory.IntraCommunity,
        "O" => VatCategory.Other,
        _ => throw new ArgumentException($"Unknown VAT category code: {code}", nameof(code)),
    };
}
