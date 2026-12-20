using LogiEdge.Service.Invoicing.Data;
using LogiEdge.WebUI.Invoicing.Resources;
using Microsoft.Extensions.Localization;

namespace LogiEdge.WebUI.Invoicing.Components
{
    /// <summary>Localized display labels for <see cref="VatCategory"/> values in the Invoicing UI.</summary>
    public static class VatCategoryLabelExtensions
    {
        /// <summary>Localized label for a VAT category, falling back to the EN16931 category code.</summary>
        public static string ExemptionCategoryLabel(this VatCategory category, IStringLocalizer<InvoicingUi> L) => category switch
        {
            VatCategory.Exempt => L["VatCategoryExemptLabel"],
            VatCategory.ReverseCharge => L["VatCategoryReverseChargeLabel"],
            VatCategory.Export => L["VatCategoryExportLabel"],
            VatCategory.IntraCommunity => L["VatCategoryIntraCommunityLabel"],
            _ => category.ToCode(),
        };
    }
}
