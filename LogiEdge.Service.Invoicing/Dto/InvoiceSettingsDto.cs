namespace LogiEdge.Service.Invoicing.Dto;

public class InvoiceSettingsDto
{
    public string SellerName { get; set; } = string.Empty;
    public string SellerStreet { get; set; } = string.Empty;
    public string? SellerHouseNumber { get; set; }
    public string SellerZipCode { get; set; } = string.Empty;
    public string SellerCity { get; set; } = string.Empty;
    public string SellerCountryCode { get; set; } = "DE";
    public string? SellerVatId { get; set; }
    public string? SellerTaxNumber { get; set; }
    public string? SellerIban { get; set; }
    public string? SellerBic { get; set; }

    public string Currency { get; set; } = "EUR";
    public string NumberingPattern { get; set; } = "RE-{yyyy}-####";
    public long Sequence { get; set; }
    public string CreditNumberingPattern { get; set; } = "GS-{yyyy}-####";
    public long CreditSequence { get; set; }

    public string? DefaultPaymentTermsText { get; set; }
    /// <summary>General payment target in days (0..999 when set; null = no due date).</summary>
    public int? PaymentTermsDays { get; set; }
    public string? DefaultPaymentMeansCode { get; set; } = "58";
    public Guid? DefaultTemplateId { get; set; }
}
