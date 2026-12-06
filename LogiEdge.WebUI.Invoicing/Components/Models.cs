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

        /// <summary>Raised whenever any editable property changes (wired by the editor to recompute live totals and enqueue an auto-save).</summary>
        public Action? Changed { get; set; }

        public string Description
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value ?? string.Empty;
                    Changed?.Invoke();
                }
            }
        } = string.Empty;

        public string? Detail
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    Changed?.Invoke();
                }
            }
        }

        /// <summary>Optional line-level performance date (Leistungsdatum); emitted as Factur-X BT-X-85 when set.</summary>
        public DateOnly? PerformanceDate
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    Changed?.Invoke();
                }
            }
        }

        public decimal Quantity
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    Changed?.Invoke();
                }
            }
        } = 1m;

        public string UnitCode
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value ?? string.Empty;
                    Changed?.Invoke();
                }
            }
        } = "H87";

        public decimal NetUnitPrice
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    Changed?.Invoke();
                }
            }
        }

        public decimal VatRate
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    Changed?.Invoke();
                }
            }
        } = 19m;

        public VatCategory VatCategory
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    Changed?.Invoke();
                }
            }
        } = VatCategory.Standard;

        /// <summary>Provenance when the line was inserted from a building block (preserved on round-trip).</summary>
        public Guid? BuildingBlockPositionId { get; set; }

        public List<InvoiceAdjustmentEditModel> Adjustments { get; set; } = [];
    }

    /// <summary>
    /// Mutable edit model for one trade allowance/charge, editable inline like an invoice line.
    /// Amount and Percent are positive magnitudes (XOR); a fresh row has neither set until filled out.
    /// </summary>
    public class InvoiceAdjustmentEditModel
    {
        public Guid Key { get; init; } = Guid.NewGuid();

        /// <summary>Raised whenever any editable property changes (wired to recompute live totals and enqueue an auto-save).</summary>
        public Action? Changed { get; set; }

        public AdjustmentType Type
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value;
                    Changed?.Invoke();
                }
            }
        } = AdjustmentType.Allowance;

        public decimal? Amount { get; set; }
        public decimal? Percent { get; set; }

        /// <summary>true when the adjustment is percent-based (the XOR switch between Amount and Percent).</summary>
        public bool IsPercent
        {
            get => Percent is not null;
            set
            {
                if (value == (Percent is not null))
                    return;

                decimal magnitude = Amount ?? Percent ?? 0m;
                if (value)
                {
                    Amount = null;
                    Percent = magnitude > 0m ? magnitude : null;
                    VatRate = null; // percent adjustments are allocated across all categories; no rate needed
                }
                else
                {
                    Percent = null;
                    Amount = magnitude > 0m ? magnitude : null;
                }

                Changed?.Invoke();
            }
        }

        /// <summary>The single editable magnitude (bound to the value input); written to whichever of Amount/Percent is active.</summary>
        public decimal Value
        {
            get => Amount ?? Percent ?? 0m;
            set
            {
                decimal? current = IsPercent ? Percent : Amount;
                if (current == value)
                    return;

                if (IsPercent)
                    Percent = value;
                else
                    Amount = value;

                Changed?.Invoke();
            }
        }

        /// <summary>Binding facade for the VAT rate input (document-level absolute adjustments only).</summary>
        public decimal VatRateInput
        {
            get => VatRate ?? 19m;
            set
            {
                if (VatRate != value)
                {
                    VatRate = value;
                    Changed?.Invoke();
                }
            }
        }

        public string Reason
        {
            get;
            set
            {
                if (field != value)
                {
                    field = value ?? string.Empty;
                    Changed?.Invoke();
                }
            }
        } = string.Empty;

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
