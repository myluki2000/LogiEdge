namespace LogiEdge.Service.Invoicing.Data;

/// <summary>Kind of document. Maps to CII BT-3 invoice type codes 380 (Invoice) / 381 (CreditNote = Gutschrift) / 384 (Correction = Rechnungskorrektur).</summary>
public enum InvoiceKind
{
    Invoice,
    CreditNote,
    Correction,
}

public enum InvoiceStatus
{
    Draft,
    Issued,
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

    /// <summary>Factur-X BR-E/AE/G/IC-10: these categories require a free-text exemption reason
    /// (BT-120); BR-E/AE/G/IC-09 additionally require a zero VAT amount (rate 0).</summary>
    public static bool RequiresExemptionReason(this VatCategory category) => category switch
    {
        VatCategory.Exempt => true,
        VatCategory.ReverseCharge => true,
        VatCategory.Export => true,
        VatCategory.IntraCommunity => true,
        _ => false,
    };

    /// <summary>EN 16931 BR-CO-04 category/rate consistency: these categories must carry a VAT
    /// rate of exactly 0 (the exemption categories per BR-E/AE/G/IC-09 plus the zero-rated Z).</summary>
    public static bool RequiresZeroRate(this VatCategory category)
        => category == VatCategory.Zero || category.RequiresExemptionReason();
}
