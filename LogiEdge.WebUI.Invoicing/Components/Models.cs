using System.Globalization;
using LogiEdge.WebUI.Invoicing.Resources;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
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

    /// <summary>
    /// Mutable edit model for the invoice's top-level (header) data in the draft editor: buyer
    /// snapshot, terms &amp; notes, and payment fields. The line-level counterpart is
    /// <see cref="InvoiceLineEditModel"/>; both are dumb data holders — the editor
    /// enqueues auto-saves explicitly from its event handlers, so no change notification is needed here.
    /// DTO mapping lives in this model so the editor's init and persist paths stay thin.
    /// </summary>
    public class InvoiceHeaderEditModel
    {
        // --- Buyer snapshot -----------------------------------------------------------------

        public string BuyerName { get; set; } = string.Empty;
        public string BuyerStreet { get; set; } = string.Empty;
        public string? BuyerHouseNumber { get; set; }
        public string BuyerZipCode { get; set; } = string.Empty;
        public string BuyerCity { get; set; } = string.Empty;
        public string BuyerCountryCode { get; set; } = "DE";
        public string? BuyerVatId { get; set; }

        // --- Terms & notes ------------------------------------------------------------------

        public string? OrderReference { get; set; }
        /// <summary>For credit notes and corrections: the original invoice number (BT-25).</summary>
        public string? OriginalInvoiceNumber { get; set; }
        /// <summary>For corrections: issue date of the referenced original invoice (BT-26).</summary>
        public DateOnly? PrecedingInvoiceIssueDate { get; set; }
        /// <summary>For corrections: reason for the correction (required at issue).</summary>
        public string? CorrectionReason { get; set; }
        /// <summary>Free-text VAT exemption reasons (BT-120), one entry per used category E/AE/G/K.</summary>
        public Dictionary<VatCategory, string?> ExemptionReasons { get; set; } = [];
        /// <summary>Delivery/performance date (Leistungsdatum); optional on drafts, required before issuing.</summary>
        public DateOnly? PerformanceDate { get; set; }
        public string? Notes { get; set; }
        public string? PaymentTermsText { get; set; }
        /// <summary>Payment target in days (0..999 when set); snapshotted at creation, editable on drafts, drives the {days} placeholder and the computed due date.</summary>
        public int? PaymentTermsDays { get; set; }
        public string? PaymentMeansCode { get; set; }
        public decimal PrepaidAmount { get; set; }

        /// <summary>Initializes the model from the loaded invoice DTO (header data only; lines and
        /// adjustments are mapped separately by the editor into their own edit models).</summary>
        public static InvoiceHeaderEditModel FromDto(InvoiceDto dto) => new()
        {
            BuyerName = dto.BuyerName,
            BuyerStreet = dto.BuyerStreet,
            BuyerHouseNumber = dto.BuyerHouseNumber,
            BuyerZipCode = dto.BuyerZipCode,
            BuyerCity = dto.BuyerCity,
            BuyerCountryCode = dto.BuyerCountryCode,
            BuyerVatId = dto.BuyerVatId,
            OrderReference = dto.OrderReference,
            OriginalInvoiceNumber = dto.OriginalInvoiceNumber,
            PrecedingInvoiceIssueDate = dto.PrecedingInvoiceIssueDate,
            CorrectionReason = dto.CorrectionReason,
            ExemptionReasons = dto.ExemptionReasons.ToDictionary(e => e.VatCategory, e => e.Reason),
            PerformanceDate = dto.PerformanceDate,
            Notes = dto.Notes,
            PaymentTermsText = dto.PaymentTermsText,
            PaymentTermsDays = dto.PaymentTermsDays,
            PaymentMeansCode = dto.PaymentMeansCode,
            PrepaidAmount = dto.PrepaidAmount,
        };

        /// <summary>Applies the current customer data onto the buyer fields — the "update &amp; continue"
        /// path of the pre-issue buyer-change warning (mapped exactly like the draft's buyer snapshot).</summary>
        public void UpdateBuyerFrom(CustomerBuyerSnapshotDto snapshot)
        {
            BuyerName = snapshot.Name;
            BuyerStreet = snapshot.Street;
            BuyerHouseNumber = snapshot.HouseNumber;
            BuyerZipCode = snapshot.ZipCode;
            BuyerCity = snapshot.City;
            BuyerCountryCode = snapshot.CountryCode;
            BuyerVatId = snapshot.VatId;
        }

        /// <summary>Maps the header fields onto an update request the way the editor persists them: trimmed
        /// strings, blank → null, and kind-gated fields (original invoice number / preceding issue date /
        /// correction reason) cleared when they do not apply to the invoice kind.</summary>
        public void ApplyTo(UpdateInvoiceRequest request, InvoiceKind kind)
        {
            request.BuyerName = BuyerName.Trim();
            request.BuyerStreet = BuyerStreet.Trim();
            request.BuyerHouseNumber = BuyerHouseNumber.NullIfEmpty();
            request.BuyerZipCode = BuyerZipCode.Trim();
            request.BuyerCity = BuyerCity.Trim();
            request.BuyerCountryCode = BuyerCountryCode.Trim();
            request.BuyerVatId = BuyerVatId.NullIfEmpty();
            request.OrderReference = OrderReference.NullIfEmpty();
            request.OriginalInvoiceNumber = kind != InvoiceKind.Invoice ? OriginalInvoiceNumber.NullIfEmpty() : null;
            request.PrecedingInvoiceIssueDate = kind == InvoiceKind.Correction ? PrecedingInvoiceIssueDate : null;
            request.CorrectionReason = kind == InvoiceKind.Correction ? CorrectionReason.NullIfEmpty() : null;
            request.ExemptionReasons = [.. ExemptionReasons
                .Where(e => !string.IsNullOrWhiteSpace(e.Value))
                .Select(e => new InvoiceExemptionReasonValueDto { VatCategory = e.Key, Reason = e.Value!.Trim() })];
            request.PerformanceDate = PerformanceDate;
            request.Notes = Notes.NullIfEmpty();
            request.PaymentTermsText = PaymentTermsText.NullIfEmpty();
            request.PaymentTermsDays = PaymentTermsDays;
            request.PaymentMeansCode = PaymentMeansCode.NullIfEmpty();
            request.PrepaidAmount = PrepaidAmount;
        }

        /// <summary>Applies the header fields onto the live-totals calculation snapshot. Blank buyer fields
        /// get a " " placeholder to satisfy the DTO's required properties — the calculation engine never
        /// reads them.</summary>
        public void ApplyTo(InvoiceDto snapshot)
        {
            snapshot.PrepaidAmount = PrepaidAmount;
            snapshot.BuyerName = string.IsNullOrWhiteSpace(BuyerName) ? " " : BuyerName;
            snapshot.BuyerStreet = string.IsNullOrWhiteSpace(BuyerStreet) ? " " : BuyerStreet;
            snapshot.BuyerZipCode = string.IsNullOrWhiteSpace(BuyerZipCode) ? " " : BuyerZipCode;
            snapshot.BuyerCity = string.IsNullOrWhiteSpace(BuyerCity) ? " " : BuyerCity;
            snapshot.BuyerCountryCode = string.IsNullOrWhiteSpace(BuyerCountryCode) ? " " : BuyerCountryCode;
        }

        /// <summary>Snapshot of the current editor state as a DTO for the live-totals calculation: lines and
        /// document adjustments come in from the editor's edit state, kind/currency are the invoice's metadata.
        /// The header fields are mapped by <see cref="ApplyTo(InvoiceDto)"/>; seller/address placeholders satisfy
        /// the DTO's required properties, which the calculation never reads.</summary>
        public InvoiceDto ToInvoiceDto(
            IReadOnlyList<InvoiceLineEditModel> lines,
            IReadOnlyList<InvoiceAdjustmentEditModel> documentAdjustments,
            InvoiceKind kind,
            string currency)
        {
            InvoiceDto dto = new()
            {
                Id = Guid.NewGuid(), // arbitrary: the mapper never persists it
                Kind = kind,
                Currency = currency,
                // Required buyer fields: placeholders — ApplyTo below applies the real values
                // (blank → " "), keeping the calculation snapshot's required properties satisfied.
                BuyerName = " ",
                BuyerStreet = " ",
                BuyerZipCode = " ",
                BuyerCity = " ",
                BuyerCountryCode = " ",
                SellerName = " ",
                SellerStreet = " ",
                SellerZipCode = " ",
                SellerCity = " ",
                SellerCountryCode = " ",
                Lines = lines
                    .Select((line, index) => new InvoiceLineDto
                    {
                        Id = line.Key,
                        Position = index + 1,
                        Description = line.Description,
                        Detail = line.Detail,
                        Quantity = line.Quantity,
                        UnitCode = line.UnitCode,
                        NetUnitPrice = line.NetUnitPrice,
                        VatRate = line.VatRate,
                        VatCategory = line.VatCategory,
                    })
                    .ToList(),
                // Flat DTO shape: line adjustments carry their LineId, document adjustments leave it null.
                Adjustments = lines
                    .SelectMany(line => line.Adjustments
                        .Select(adjustment => new InvoiceAdjustmentDto
                        {
                            LineId = line.Key,
                            Amount = adjustment.Amount,
                            Percent = adjustment.Percent,
                            Reason = adjustment.Reason,
                        }))
                    .Concat(documentAdjustments
                        .Select(adjustment => new InvoiceAdjustmentDto
                        {
                            Amount = adjustment.Amount,
                            Percent = adjustment.Percent,
                            Reason = adjustment.Reason,
                            VatRate = adjustment.VatRate,
                        }))
                    .ToList(),
            };
            ApplyTo(dto);
            return dto;
        }
    }
}
