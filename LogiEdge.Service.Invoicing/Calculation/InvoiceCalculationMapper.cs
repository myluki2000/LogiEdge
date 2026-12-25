using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Services;
using LogiEdge.Shared.Utility;
using LogiEdge.Shared.Units;
using System.Globalization;

namespace LogiEdge.Service.Invoicing.Calculation;

/// <summary>
/// Shared mapping from the invoice entity (issue pipeline) or invoice DTO (UI for live totals)
/// to the pure calculation engine input (and to the print model for PDF rendering).
/// Lines are always ordered by Position, which keeps engine result indices aligned with the
/// source's line order.
/// </summary>
public static class InvoiceCalculationMapper
{
    public static InvoiceCalculationInput ToCalculationInput(Invoice invoice)
    {
        List<LineCalculationInput> lines = invoice.Lines
            .OrderBy(line => line.Position)
            .Select(line => new LineCalculationInput(
                line.Position,
                line.Quantity,
                line.NetUnitPrice,
                line.VatRate,
                line.VatCategory,
                line.Adjustments.Select(adj => ToAdjustmentInput(adj.Amount, adj.Percent, adj.Reason, null)).ToList()))
            .ToList();

        List<AdjustmentCalculationInput> documentAdjustments = invoice.Adjustments
            .Where(a => a.LineId is null)
            .Select(adj => ToAdjustmentInput(adj.Amount, adj.Percent, adj.Reason, adj.VatRate))
            .ToList();

        return new InvoiceCalculationInput(
            invoice.Kind,
            invoice.Currency,
            invoice.PrepaidAmount,
            lines,
            documentAdjustments);
    }

    /// <summary>Maps a loaded invoice DTO (UI live totals) to the engine input. Line adjustments
    /// are matched to their line via LineId, mirroring the entity graph's nesting.</summary>
    public static InvoiceCalculationInput ToCalculationInput(InvoiceDto invoice)
    {
        List<LineCalculationInput> lines = invoice.Lines
            .OrderBy(line => line.Position)
            .Select(line => new LineCalculationInput(
                line.Position,
                line.Quantity,
                line.NetUnitPrice,
                line.VatRate,
                line.VatCategory,
                invoice.Adjustments
                    .Where(adj => adj.LineId == line.Id)
                    .Select(adj => ToAdjustmentInput(adj.Amount, adj.Percent, adj.Reason, null))
                    .ToList()))
            .ToList();

        List<AdjustmentCalculationInput> documentAdjustments = invoice.Adjustments
            .Where(a => a.LineId is null)
            .Select(adj => ToAdjustmentInput(adj.Amount, adj.Percent, adj.Reason, adj.VatRate))
            .ToList();

        return new InvoiceCalculationInput(
            invoice.Kind,
            invoice.Currency,
            invoice.PrepaidAmount,
            lines,
            documentAdjustments);
    }

    /// <summary>Builds the print model consumed by the default invoice template (see InvoicePrintModel).</summary>
    /// <remarks>Unit names are resolved with <see cref="PrintCulture"/> because both bundled templates are
    /// German documents and the issue pipeline carries no UI culture.</remarks>
    /// <param name="preview">Draft preview: no document number (none is assigned before issue), a
    /// possibly missing performance date and a preliminary due date (today + payment target days)
    /// — the model is then explicitly marked as a preview.</param>
    public static InvoicePrintModel ToPrintModel(Invoice invoice, InvoiceCalculationResult calculation, bool preview = false)
    {
        Dictionary<int, LineCalculationResult> lineResultsByPosition =
            calculation.Lines.ToDictionary(line => line.Position);

        // Date basis for the print model: local calendar date of the UTC issue timestamp, or — for
        // unissued drafts — the server-local today (the date BT-2 would show if issued today).
        DateOnly issueDateBasis = invoice.IssuedAtUtc is { } printIssueDateUtc
            ? InvoiceDates.LocalIssueDate(printIssueDateUtc)
            : DateOnly.FromDateTime(DateTime.Now);

        return new InvoicePrintModel
        {
            Kind = invoice.Kind.ToString(),
            Number = preview ? null : invoice.Number,
            // Kind Unspecified so the template's toLocaleDateString shows this day regardless of
            // the browser's time zone.
            IssueDate = issueDateBasis.ToDateTime(TimeOnly.MinValue),
            IsPreview = preview,
            // Issue path: guaranteed by ValidateForIssue; fail loudly if that ever changes. Preview path:
            // a draft without a performance date renders with an empty placeholder.
            PerformanceDate = preview
                ? invoice.PerformanceDate
                : invoice.PerformanceDate
                    ?? throw new InvalidOperationException("Cannot render an invoice without a performance date (required before issuing)."),
            OrderReference = invoice.OrderReference,
            Currency = invoice.Currency,
            OriginalInvoiceNumber = invoice.OriginalInvoiceNumber,
            PrecedingInvoiceIssueDate = invoice.PrecedingInvoiceIssueDate,
            CorrectionReason = invoice.CorrectionReason,
            Seller = new PrintParty
            {
                Name = invoice.SellerName,
                Street = invoice.SellerStreet,
                HouseNumber = invoice.SellerHouseNumber,
                ZipCode = invoice.SellerZipCode,
                City = invoice.SellerCity,
                CountryCode = invoice.SellerCountryCode,
                // English display name on purpose (user decision): the address should read
                // "Germany", not "DE"/"Deutschland". Unknown codes fall back to the code itself.
                CountryName = CountryCodes.DisplayName(invoice.SellerCountryCode) ?? invoice.SellerCountryCode,
                VatId = invoice.SellerVatId,
            },
            Buyer = new PrintParty
            {
                Name = invoice.BuyerName,
                Street = invoice.BuyerStreet,
                HouseNumber = invoice.BuyerHouseNumber,
                ZipCode = invoice.BuyerZipCode,
                City = invoice.BuyerCity,
                CountryCode = invoice.BuyerCountryCode,
                CountryName = CountryCodes.DisplayName(invoice.BuyerCountryCode) ?? invoice.BuyerCountryCode,
                VatId = invoice.BuyerVatId,
            },
            Notes = invoice.Notes,
            PaymentTermsText = PaymentTerms.ResolveDaysPlaceholder(invoice.PaymentTermsText, invoice.PaymentTermsDays),
            // Issued invoices carry the computed due date. Draft previews get a preliminary one (basis date + payment target days)
            DueDate = invoice.DueDate
                ?? (preview
                    && invoice.Kind is not (InvoiceKind.CreditNote or InvoiceKind.Correction)
                    && invoice.PaymentTermsDays is { } previewDays
                    ? issueDateBasis.AddDays(previewDays)
                    : null),
            PaymentMeansCode = invoice.PaymentMeansCode,
            Iban = invoice.SellerIban,
            Bic = invoice.SellerBic,
            Lines = invoice.Lines
                .OrderBy(line => line.Position)
                .Select(line => new PrintLine
                {
                    Position = line.Position,
                    Description = line.Description,
                    Detail = line.Detail,
                    PerformanceDate = line.PerformanceDate,
                    Quantity = line.Quantity,
                    UnitCode = line.UnitCode,
                    UnitName = MeasureUnits.DisplayName(line.UnitCode, PrintCulture)!,
                    NetUnitPrice = line.NetUnitPrice,
                    VatRate = line.VatRate,
                    VatCategoryCode = line.VatCategory.ToCode(),
                    Adjustments = line.Adjustments
                        .Select((adj, index) => new PrintAdjustment
                        {
                            Amount = adj.Amount,
                            Percent = adj.Percent,
                            Reason = adj.Reason,
                            // The engine preserves adjustment order within a line.
                            // Signed contribution (not the emission-space ActualAmount, a positive
                            // magnitude for 380s), so the template's amount column carries the
                            // arithmetic sign: allowances negative, charges positive.
                            ComputedAmount = lineResultsByPosition[line.Position].Adjustments[index].ContributionToTaxBasis,
                        })
                        .ToList(),
                })
                .ToList(),
            DocumentAdjustments = invoice.Adjustments
                .Where(a => a.LineId is null)
                .Select(a => new PrintAdjustment
                {
                    Amount = a.Amount,
                    Percent = a.Percent,
                    Reason = a.Reason,
                })
                .ToList(),
            VatCategories = calculation.VatCategories
                .Select(vat => new PrintVatCategory
                {
                    Category = vat.Category.ToCode(),
                    CategoryCode = vat.Category.ToCode(),
                    Rate = vat.Rate,
                    ExemptionReason = invoice.ExemptionReasons
                        .FirstOrDefault(e => e.VatCategory == vat.Category)?.Reason,
                    TaxBasis = vat.TaxBasisAmount,
                    Vat = vat.CalculatedVat,
                })
                .ToList(),
            Totals = new PrintTotals
            {
                LineTotal = calculation.LineTotalAmount,
                AllowanceTotal = calculation.AllowanceTotalAmount,
                ChargeTotal = calculation.ChargeTotalAmount,
                TaxBasisTotal = calculation.TaxBasisTotalAmount,
                TaxTotal = calculation.TaxTotalAmount,
                GrandTotal = calculation.GrandTotalAmount,
                Prepaid = invoice.PrepaidAmount,
                DuePayable = calculation.DuePayableAmount,
            },
            LineTotals = calculation.Lines
                .Select(line => new PrintLineTotal { Position = line.Position, NetAmount = line.NetAmount })
                .ToList(),
        };
    }

    /// <summary>Culture for display strings in the print model (unit names). The bundled templates
    /// ("Menge", "Einzelpreis", …) are German; pass a culture here once the pipeline gains one.</summary>
    private static readonly CultureInfo PrintCulture = new CultureInfo("de");

    /// <summary>
    /// The engine only uses the VAT rate for document-level absolute adjustments (category
    /// attribution), so each call site passes it explicitly: null in the line loop, the
    /// adjustment's VatRate in the document loop.
    /// </summary>
    private static AdjustmentCalculationInput ToAdjustmentInput(decimal? amount, decimal? percent, string reason, decimal? vatRate) =>
        new(amount, percent, reason, vatRate);
}
