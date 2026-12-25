using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>
/// Builds the fixture Invoice entities (plain POCOs, no EF) and maps them to the calculation
/// input records per Calculation/Contracts.cs before running InvoiceCalculator.Calculate. The
/// mapping mirrors what the issue pipeline will do in the app; kept test-local for now.
/// </summary>
internal static class ZugferdTestHelper
{
    // ------------------------------------------------------------------ entity → input mapping

    public static InvoiceCalculationInput ToCalculationInput(Invoice invoice) => new(
        invoice.Kind,
        invoice.Currency,
        invoice.PrepaidAmount,
        invoice.Lines
            .OrderBy(line => line.Position)
            .Select(line => new LineCalculationInput(
                line.Position,
                line.Quantity,
                line.NetUnitPrice,
                line.VatRate,
                line.VatCategory,
                line.Adjustments.Select(ToAdjustmentInput).ToList()))
            .ToList(),
        invoice.Adjustments
            .Where(adjustment => adjustment.LineId is null)
            .Select(ToAdjustmentInput)
            .ToList());

    private static AdjustmentCalculationInput ToAdjustmentInput(InvoiceAdjustment adjustment) => new(
        adjustment.Amount,
        adjustment.Percent,
        adjustment.Reason,
        adjustment.VatRate);

    /// <summary>Runs the calculation engine for an entity; the pair feeds ZugferdXmlWriter.Write.</summary>
    public static (Invoice Invoice, InvoiceCalculationResult Calculation) Calculate(Invoice invoice) =>
        (invoice, InvoiceCalculator.Calculate(ToCalculationInput(invoice)));

    // ------------------------------------------------------------------ fixture builders

    /// <summary>(a) Simple two-line single-rate invoice with payment means + IBAN/BIC.</summary>
    public static Invoice SimpleInvoice()
    {
        var invoice = NewDocument("RE-2026-0001", new DateTime(2026, 11, 20, 10, 30, 0, DateTimeKind.Utc));
        invoice.PerformanceDate = new DateOnly(2026, 11, 18);
        invoice.Notes = "Vielen Dank für Ihren Auftrag.";
        invoice.PaymentMeansCode = "58";
        invoice.PaymentTermsText = "Zahlbar innerhalb 30 Tagen netto";

        invoice.Lines.Add(NewLine(1, "Bürostuhl ergonomisch", "Schwarz, mit Armlehnen", 2m, 149.90m));
        invoice.Lines.Add(NewLine(2, "Tischlampe LED", null, 1m, 39.50m));

        return invoice;
    }

    /// <summary>
    /// (b) Multi-rate (19% + 7%) invoice with line-level percent + absolute adjustments and
    /// document-level percent + absolute adjustments (E19-style shape).
    /// </summary>
    public static Invoice MultiRateAdjustmentsInvoice()
    {
        var invoice = NewDocument("RE-2026-0002", new DateTime(2026, 11, 25, 8, 0, 0, DateTimeKind.Utc));
        invoice.PerformanceDate = new DateOnly(2026, 11, 24);
        invoice.OrderReference = "BEST-4711";

        var lineOne = NewLine(1, "Kunstrasen grün", "300cm x 100 cm", 2m, 4.50m);
        lineOne.Adjustments.Add(NewAdjustment(lineOne.Id, percent: -10m, reason: "Mengenrabatt"));
        invoice.Lines.Add(lineOne);

        var lineTwo = NewLine(2, "Mineralwasser Medium 12 x 1l PET", null, 5m, 5.49m, vatRate: 7m);
        lineTwo.Adjustments.Add(NewAdjustment(lineTwo.Id, amount: 1.00m, reason: "Verpackung"));
        invoice.Lines.Add(lineTwo);

        invoice.Adjustments.Add(NewAdjustment(null, percent: -5m, reason: "Sondernachlass"));
        invoice.Adjustments.Add(NewAdjustment(null, amount: 5.80m, vatRate: 7m, reason: "Versandkosten"));

        return invoice;
    }

    /// <summary>
    /// (c) Credit note (381) with negative quantities, a mirrored line discount and the
    /// OriginalInvoiceNumber reference (X16-style shape).
    /// </summary>
    public static Invoice CreditNoteFixture()
    {
        var invoice = NewDocument("GU-2026-0001", new DateTime(2026, 11, 27, 15, 45, 0, DateTimeKind.Utc));
        invoice.PerformanceDate = new DateOnly(2026, 11, 26);
        invoice.Kind = InvoiceKind.CreditNote;
        invoice.OriginalInvoiceNumber = "RE-2026-0003";
        invoice.PaymentMeansCode = "58";

        var lineOne = NewLine(1, "Bürostuhl ergonomisch", "Schwarz, mit Armlehnen", -2m, 149.90m);
        lineOne.Adjustments.Add(NewAdjustment(lineOne.Id, percent: -10m, reason: "Mengenrabatt"));
        invoice.Lines.Add(lineOne);

        invoice.Lines.Add(NewLine(2, "Tischlampe LED", null, -1m, 39.50m));

        invoice.Adjustments.Add(NewAdjustment(null, amount: -10.00m, vatRate: 19m, reason: "Gutschriftsrabatt"));

        return invoice;
    }

    /// <summary>
    /// (d) Correction invoice (384), full mirror / Storno of a source invoice (canonical use
    /// case A): positive unit prices with negated quantities, document-level absolute
    /// allowance and charge mirrored with flipped signs (kind-swap representation) plus a
    /// document-level percent allowance carried over unchanged (the engine negates its
    /// contribution through the already-flipped line bases), BT-25 + BT-26 set and
    /// correction reason AND notes set (two IncludedNotes).
    /// </summary>
    public static Invoice CorrectionStorno()
    {
        var invoice = NewDocument("RE-2026-0012", new DateTime(2026, 11, 28, 9, 15, 0, DateTimeKind.Utc));
        invoice.PerformanceDate = new DateOnly(2026, 11, 18);
        invoice.Kind = InvoiceKind.Correction;
        invoice.OriginalInvoiceNumber = "RE-2026-0004";
        invoice.PrecedingInvoiceIssueDate = new DateOnly(2026, 11, 20);
        invoice.CorrectionReason = "Falsch berechnete Positionen auf der Originalrechnung.";
        invoice.Notes = "Korrektur aus Anlass der Kundenreklamation vom 26.11.2026.";
        invoice.PaymentMeansCode = "58";
        invoice.PaymentTermsText = "Zahlbar innerhalb 30 Tagen netto";

        invoice.Lines.Add(NewLine(1, "Bürostuhl ergonomisch", "Schwarz, mit Armlehnen", -2m, 149.90m));
        invoice.Lines.Add(NewLine(2, "Tischlampe LED", null, -1m, 39.50m));

        invoice.Adjustments.Add(NewAdjustment(null, percent: -5m, reason: "Treuerabatt"));
        invoice.Adjustments.Add(NewAdjustment(null, amount: 10.00m, vatRate: 19m, reason: "Sondernachlass"));
        invoice.Adjustments.Add(NewAdjustment(null, amount: -5.80m, vatRate: 19m, reason: "Versandkosten"));

        return invoice;
    }

    /// <summary>
    /// (e) Correction invoice (384), pure addition (use case C): only new positive lines for
    /// items forgotten on the original — no negative positions anywhere (the accepted
    /// extension beyond the official example set), BT-25 + reason set, BT-26 and notes unset.
    /// </summary>
    public static Invoice CorrectionAddition()
    {
        var invoice = NewDocument("RE-2026-0013", new DateTime(2026, 11, 29, 14, 5, 0, DateTimeKind.Utc));
        invoice.PerformanceDate = new DateOnly(2026, 11, 18);
        invoice.Kind = InvoiceKind.Correction;
        invoice.OriginalInvoiceNumber = "RE-2026-0004";
        invoice.CorrectionReason = "Vergessene Positionen der Originalrechnung nachträglich in Rechnung gestellt.";

        invoice.Lines.Add(NewLine(1, "Kabelkanal weiß 2 m", null, 10m, 3.50m));
        invoice.Lines.Add(NewLine(2, "Montagezeit Standard", "pauschal", 1.5m, 45.00m));

        return invoice;
    }

    /// <summary>
    /// (f) Reverse-charge (AE) invoice: one zero-rated line with the AE category's exemption
    /// reason (BT-120) set. Used by ExemptionReasonTests to pin header-level BT-120 emission.
    /// </summary>
    public static Invoice ReverseChargeInvoice()
    {
        var invoice = NewDocument("RE-2026-0014", new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc));
        invoice.PerformanceDate = new DateOnly(2026, 11, 28);
        invoice.ExemptionReasons.Add(new InvoiceExemptionReason
        {
            VatCategory = VatCategory.ReverseCharge,
            Reason = "Steuerschuldnerschaft des Leistungsempfängers",
        });

        invoice.Lines.Add(NewLine(1, "Consulting Januar", null, 10m, 120.00m,
            vatRate: 0m, vatCategory: VatCategory.ReverseCharge));

        return invoice;
    }

    /// <summary>
    /// (g) Regular invoice (380) with a payment target: BT-20 text carrying the {days}
    /// placeholder (resolved to "14" at emission) plus the computed absolute due date (BT-9).
    /// </summary>
    public static Invoice InvoiceWithDueDate()
    {
        var invoice = NewDocument("RE-2026-0015", new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc));
        invoice.PerformanceDate = new DateOnly(2026, 11, 28);
        invoice.PaymentMeansCode = "58";
        invoice.PaymentTermsText = "Zahlbar innerhalb {days} Tagen netto.";
        invoice.PaymentTermsDays = 14;
        invoice.DueDate = new DateOnly(2026, 12, 15);

        invoice.Lines.Add(NewLine(1, "Bürostuhl ergonomisch", "Schwarz, mit Armlehnen", 2m, 149.90m));
        invoice.Lines.Add(NewLine(2, "Tischlampe LED", null, 1m, 39.50m));

        return invoice;
    }

    // ------------------------------------------------------------------ entity builders

    private static Invoice NewDocument(string number, DateTime issuedAtUtc) => new()
    {
        Number = number,
        IssuedAtUtc = issuedAtUtc,
        Status = InvoiceStatus.Issued,
        Currency = "EUR",

        BuyerName = "Kunden AG",
        BuyerStreet = "Kundenweg",
        BuyerHouseNumber = "5",
        BuyerZipCode = "80331",
        BuyerCity = "München",
        BuyerCountryCode = "DE",
        BuyerVatId = "DE987654321",

        SellerName = "LogiEdge GmbH",
        SellerStreet = "Musterstraße",
        SellerHouseNumber = "12",
        SellerZipCode = "10115",
        SellerCity = "Berlin",
        SellerCountryCode = "DE",
        SellerVatId = "DE123456789",
        SellerTaxNumber = "123/456/78901",
        SellerIban = "DE89370400440532013000",
        SellerBic = "COBADEFFXXX",

        CreatedAtUtc = issuedAtUtc,
        UpdatedAtUtc = issuedAtUtc,
    };

    private static InvoiceLine NewLine(int position, string description, string? detail, decimal quantity, decimal netUnitPrice, decimal vatRate = 19m,
        VatCategory vatCategory = VatCategory.Standard) => new()
    {
        // Real id: line-level adjustments reference it via LineId (level is derivable from that).
        Id = Guid.NewGuid(),
        Position = position,
        Description = description,
        Detail = detail,
        Quantity = quantity,
        UnitCode = "H87",
        NetUnitPrice = netUnitPrice,
        VatRate = vatRate,
        VatCategory = vatCategory,
    };

    private static InvoiceAdjustment NewAdjustment(Guid? lineId, decimal? amount = null, decimal? percent = null, decimal? vatRate = null, string reason = "") => new()
    {
        LineId = lineId,
        Amount = amount,
        Percent = percent,
        VatRate = vatRate,
        Reason = reason,
    };
}
