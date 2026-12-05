using System.Globalization;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Shared.Utility;

namespace LogiEdge.WebUI.Invoicing.Components
{
    /// <summary>Mutable edit model for one invoice line in the draft editor.</summary>
    public class InvoiceLineEditModel
    {
        /// <summary>Stable UI key: the server line id once saved, a fresh Guid while unsaved.</summary>
        public Guid Key { get; init; } = Guid.NewGuid();

        /// <summary>Raised when a totals-relevant value changes (wired by the editor to recompute live totals).</summary>
        public Action? Changed { get; set; }

        private decimal _quantity = 1m;
        private decimal _netUnitPrice;
        private decimal _vatRate = 19m;

        public string Description { get; set; } = string.Empty;
        public string? Detail { get; set; }

        /// <summary>Optional line-level performance date (Leistungsdatum); emitted as Factur-X BT-X-85 when set.</summary>
        public DateOnly? PerformanceDate { get; set; }

        public decimal Quantity
        {
            get => _quantity;
            set
            {
                if (_quantity != value)
                {
                    _quantity = value;
                    Changed?.Invoke();
                }
            }
        }

        public string UnitCode { get; set; } = "H87";

        public decimal NetUnitPrice
        {
            get => _netUnitPrice;
            set
            {
                if (_netUnitPrice != value)
                {
                    _netUnitPrice = value;
                    Changed?.Invoke();
                }
            }
        }

        public decimal VatRate
        {
            get => _vatRate;
            set
            {
                if (_vatRate != value)
                {
                    _vatRate = value;
                    Changed?.Invoke();
                }
            }
        }
        private VatCategory _vatCategory = VatCategory.Standard;

        public VatCategory VatCategory
        {
            get => _vatCategory;
            set
            {
                if (_vatCategory != value)
                {
                    _vatCategory = value;
                    Changed?.Invoke();
                }
            }
        }

        /// <summary>Provenance when the line was inserted from a building block (preserved on round-trip).</summary>
        public Guid? BuildingBlockPositionId { get; set; }

        public List<InvoiceAdjustmentEditModel> Adjustments { get; set; } = [];
    }

    /// <summary>Mutable edit model for one trade allowance/charge. Amount and Percent are positive magnitudes, XOR.</summary>
    public class InvoiceAdjustmentEditModel
    {
        public Guid Key { get; init; } = Guid.NewGuid();
        public AdjustmentType Type { get; set; } = AdjustmentType.Allowance;
        public decimal? Amount { get; set; }
        public decimal? Percent { get; set; }
        public string Reason { get; set; } = string.Empty;

        /// <summary>Document-level absolute amounts only: VAT rate the adjustment is attributed to.</summary>
        public decimal? VatRate { get; set; }
    }

    public static class InvoiceUiHelpers
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        public static string FormatAmount(decimal? amount, string currency) =>
            amount is null ? "—" : $"{amount.Value.ToString("0.00", Invariant)} {currency}";

        public static string FormatRate(decimal? rate) =>
            rate is null ? "—" : $"{rate.Value.ToString("0.##", Invariant)} %";

        public static string StatusBadgeClass(InvoiceStatus status) => status switch
        {
            InvoiceStatus.Draft => "text-bg-secondary",
            InvoiceStatus.Issued => "text-bg-success",
            InvoiceStatus.Voided => "text-bg-danger",
            _ => "text-bg-light",
        };

        public static string KindLabel(InvoiceKind kind) => kind == InvoiceKind.CreditNote ? "Credit note" : "Invoice";

        /// <summary>ISO 3166-1 alpha-2 options for the manual country override (backed by the shared CountryCodes resolver).</summary>
        public static readonly (string Code, string Name)[] CountryOptions = [.. CountryCodes.Options];

        /// <summary>Country select options, including a value not present in the static list (e.g. legacy data).</summary>
        public static List<(string Code, string Name)> CountryOptionsIncluding(string? current)
        {
            List<(string Code, string Name)> options = [.. CountryOptions];
            if (!string.IsNullOrWhiteSpace(current) && !options.Any(o => o.Code == current))
                options.Add((current!.Trim(), current.Trim() + " (other)"));
            return options;
        }
    }
}
