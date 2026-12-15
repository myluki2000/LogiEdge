using System.Globalization;
using LogiEdge.WebUI.Invoicing.Resources;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Shared.Utility;
using Microsoft.Extensions.Localization;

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

        /// <summary>Clamped to 4 decimals on every keystroke (the emission precision; the engine rejects finer inputs).</summary>
        public decimal Quantity
        {
            get;
            set
            {
                if (field != value)
                {
                    field = InvoiceUiHelpers.RoundToPrecision(value, 4);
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

        /// <summary>Clamped to 4 decimals on every keystroke (the emission precision; the engine rejects finer inputs).</summary>
        public decimal NetUnitPrice
        {
            get;
            set
            {
                if (field != value)
                {
                    field = InvoiceUiHelpers.RoundToPrecision(value, 4);
                    Changed?.Invoke();
                }
            }
        }

        /// <summary>Clamped to 2 decimals on every keystroke (the emission precision; the engine rejects finer inputs).</summary>
        public decimal VatRate
        {
            get;
            set
            {
                if (field != value)
                {
                    field = InvoiceUiHelpers.RoundToPrecision(value, 2);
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
    /// Amount and Percent are signed (positive = charge, negative = allowance, XOR); a fresh row has
    /// neither set until filled out.
    /// </summary>
    public class InvoiceAdjustmentEditModel
    {
        public Guid Key { get; init; } = Guid.NewGuid();

        /// <summary>
        /// true while the row has no value yet (neither Amount nor Percent set). Such rows are
        /// work-in-progress UI state and are skipped when the editor builds its update request:
        /// the persisted model requires exactly one of the two (XOR), so sending an empty row
        /// would fail the WHOLE save — and with it every save-dependent action (building-block
        /// inserts, issue, …) with the error hidden behind open modals.
        /// </summary>
        public bool IsEmpty => Amount is null && Percent is null;

        /// <summary>Raised whenever any editable property changes (wired to recompute live totals and enqueue an auto-save).</summary>
        public Action? Changed { get; set; }

        public decimal? Amount { get; set; }
        public decimal? Percent { get; set; }

        /// <summary>Charge vs. allowance from the sign of the stored value (positive = charge, negative =
        /// allowance) — the derivation behind the CII ChargeIndicator.</summary>
        public bool IsCharge => (Amount ?? Percent ?? 0m) > 0m;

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
                    Percent = magnitude != 0m ? magnitude : null;
                    VatRate = null; // percent adjustments are allocated across all categories; no rate needed
                }
                else
                {
                    Percent = null;
                    Amount = magnitude != 0m ? magnitude : null;
                }

                Changed?.Invoke();
            }
        }

        /// <summary>The single editable magnitude (bound to the value input); written to whichever of
        /// Amount/Percent is active. Money and percent both clamp to 2 decimals on every keystroke (the emission precision).</summary>
        public decimal Value
        {
            get => Amount ?? Percent ?? 0m;
            set
            {
                decimal rounded = InvoiceUiHelpers.RoundToPrecision(value, 2);
                decimal? current = IsPercent ? Percent : Amount;
                if (current == rounded)
                    return;

                if (IsPercent)
                    Percent = rounded;
                else
                    Amount = rounded;

                Changed?.Invoke();
            }
        }

        /// <summary>Binding facade for the VAT rate input (document-level absolute adjustments only);
        /// clamps to 2 decimals on every keystroke (the emission precision).</summary>
        public decimal VatRateInput
        {
            get => VatRate ?? 19m;
            set
            {
                decimal rounded = InvoiceUiHelpers.RoundToPrecision(value, 2);
                if (VatRate != rounded)
                {
                    VatRate = rounded;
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

        /// <summary>Rounds an input to the ZUGFeRD emission precision (audit M7): 4 decimals for
        /// quantity/unit price, 2 for money and rates — the calculation engine rejects finer inputs.</summary>
        public static decimal RoundToPrecision(decimal value, int decimals) =>
            Math.Round(value, decimals, MidpointRounding.AwayFromZero);

        /// <summary>Parses the per-keystroke value of a numeric input (invariant culture, matching the
        /// browser's normalized "." decimal separator). Unparseable intermediate text (empty, "-",
        /// "1.") returns false so nothing commits.</summary>
        public static bool TryParseNumericInput(object? raw, out decimal value)
        {
            string? text = raw?.ToString();
            if (string.IsNullOrWhiteSpace(text))
            {
                value = 0m;
                return false;
            }

            return decimal.TryParse(text, NumberStyles.Number, Invariant, out value);
        }

        /// <summary>Formats an amount with the UI culture (de-DE: 1.234,56 EUR); other cultures keep the invariant output.</summary>
        public static string FormatAmount(decimal? amount, string currency, CultureInfo uiCulture) =>
            amount is null ? "—" : $"{FormatNumber(amount.Value, "0.00", uiCulture)} {currency}";

        /// <summary>Formats a VAT rate with the UI culture (de-DE: 19,5 %); other cultures keep the invariant output.</summary>
        public static string FormatRate(decimal? rate, CultureInfo uiCulture) =>
            rate is null ? "—" : $"{FormatNumber(rate.Value, "0.##", uiCulture)} %";

        /// <summary>Formats a bare number with the UI culture (de-DE: 1.234,56); other cultures keep the invariant output.</summary>
        public static string FormatNumber(decimal value, string format, CultureInfo uiCulture) =>
            IsGerman(uiCulture) ? value.ToString(format, uiCulture) : value.ToString(format, Invariant);

        /// <summary>Short date pattern per UI culture: de-DE dd.MM.yyyy, otherwise yyyy-MM-dd.</summary>
        public static string ShortDatePattern(CultureInfo uiCulture) =>
            IsGerman(uiCulture) ? "dd.MM.yyyy" : "yyyy-MM-dd";

        public static string StatusBadgeClass(InvoiceStatus status) => status switch
        {
            InvoiceStatus.Draft => "text-bg-secondary",
            InvoiceStatus.Issued => "text-bg-success",
            _ => "text-bg-light",
        };

        /// <summary>Localized display name for an invoice kind (resource keys KindInvoice/KindCreditNote/KindCorrection).</summary>
        public static string KindLabel(IStringLocalizer<InvoicingUi> localizer, InvoiceKind kind) => kind switch
        {
            InvoiceKind.CreditNote => localizer["KindCreditNote"],
            InvoiceKind.Correction => localizer["KindCorrection"],
            _ => localizer["KindInvoice"],
        };

        /// <summary>Localized display name for an invoice status (resource keys StatusDraft/StatusIssued).</summary>
        public static string StatusLabel(IStringLocalizer<InvoicingUi> localizer, InvoiceStatus status) => status switch
        {
            InvoiceStatus.Draft => localizer["StatusDraft"],
            InvoiceStatus.Issued => localizer["StatusIssued"],
            _ => status.ToString(),
        };

        /// <summary>Localized display name for an adjustment kind (resource keys AdjCharge/AdjAllowance).</summary>
        public static string AdjustmentTypeLabel(IStringLocalizer<InvoicingUi> localizer, bool isCharge) =>
            isCharge ? localizer["AdjCharge"] : localizer["AdjAllowance"];

        /// <summary>Country select options localized to the UI culture (backed by the shared CountryCodes resolver), including a value not present in the static list (e.g. legacy data).</summary>
        public static List<(string Code, string Name)> CountryOptionsForCulture(string? current, CultureInfo uiCulture, IStringLocalizer<InvoicingUi> localizer)
        {
            List<(string Code, string Name)> options = [.. CountryCodes.OptionsForCulture(uiCulture)];
            if (!string.IsNullOrWhiteSpace(current) && !options.Any(o => o.Code == current))
                options.Add((current!.Trim(), localizer["OtherSuffixFormat", current.Trim()]));
            return options;
        }

        private static bool IsGerman(CultureInfo culture) =>
            culture.TwoLetterISOLanguageName.Equals("de", StringComparison.OrdinalIgnoreCase);
    }
}
