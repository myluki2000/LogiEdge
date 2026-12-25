using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Services;

namespace LogiEdge.Service.Invoicing.Zugferd;

/// <summary>
/// Hand-rolled ZUGFeRD EXTENDED (Factur-X 1.09.2, CII D22B) XML writer for invoices (380),
/// credit notes (381) and correction invoices (384). Element order and the profile-subset restrictions follow
/// .notes/erechnung/xml-emission-checklist.md; all totals/tax values are taken verbatim from
/// <see cref="InvoiceCalculationResult"/> — this writer never recomputes money.
/// </summary>
public static class ZugferdXmlWriter
{
    public const string ConformanceUrn = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    private const string XmlDeclaration = "<?xml version='1.0' encoding='UTF-8'?>\n";

    // Exact namespace block of the official examples (checklist §7; note prefix `xs`, not `xsd`).
    private static readonly XNamespace RsmNs = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace QdtNs = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace RamNs = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace XsNs = "http://www.w3.org/2001/XMLSchema";
    private static readonly XNamespace UdtNs = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    /// <summary>
    /// Renders the full CII D22B document. <paramref name="calculation"/> must be the result of
    /// InvoiceCalculator.Calculate for this invoice — never recompute.
    /// </summary>
    public static byte[] Write(Invoice invoice, InvoiceCalculationResult calculation)
    {
        if (string.IsNullOrWhiteSpace(invoice.Number))
            throw new ArgumentException("The invoice number must be assigned before rendering (issue pipeline sets it).", nameof(invoice));
        if (invoice.IssuedAtUtc is null)
            throw new ArgumentException("The issue date must be set before rendering (issue pipeline sets it).", nameof(invoice));

        var root = new XElement(RsmNs + "CrossIndustryInvoice",
            new XAttribute(XNamespace.Xmlns + "rsm", RsmNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "qdt", QdtNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "ram", RamNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "xs", XsNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "udt", UdtNs.NamespaceName));

        var transaction = new XElement(RsmNs + "SupplyChainTradeTransaction");
        foreach (XElement line in BuildLines(invoice, calculation))
            transaction.Add(line);
        transaction.Add(BuildHeaderAgreement(invoice), BuildHeaderDelivery(invoice), BuildHeaderSettlement(invoice, calculation));

        root.Add(BuildExchangedDocumentContext(), BuildExchangedDocument(invoice), transaction);
        return Render(new XDocument(root));
    }

    // ------------------------------------------------------------------ context / document

    private static XElement BuildExchangedDocumentContext() =>
        new(RsmNs + "ExchangedDocumentContext",
            new XElement(RamNs + "GuidelineSpecifiedDocumentContextParameter",
                new XElement(RamNs + "ID", ConformanceUrn)));

    private static XElement BuildExchangedDocument(Invoice invoice)
    {
        (string Name, string TypeCode) = invoice.Kind switch
        {
            InvoiceKind.CreditNote => ("GUTSCHRIFT", "381"),
            InvoiceKind.Correction => ("RECHNUNGS-KORREKTUR", "384"),
            _ => ("RECHNUNG", "380"),
        };

        var document = new XElement(RsmNs + "ExchangedDocument",
            new XElement(RamNs + "ID", invoice.Number!),
            new XElement(RamNs + "Name", Name),
            new XElement(RamNs + "TypeCode", TypeCode),
            DateElement(InvoiceDates.LocalIssueDate(invoice)));

        // Correction reason as a dedicated IncludedNote (BT-22 usage note, SubjectCode AAI),
        // emitted before the plain notes note. The profile XSD's NoteType sequence is
        // ContentCode → Content → SubjectCode, so Content comes first (as in the official
        // examples, e.g. B02_01_Rechnungskorrektur).
        if (invoice.Kind == InvoiceKind.Correction && !string.IsNullOrWhiteSpace(invoice.CorrectionReason))
            document.Add(new XElement(RamNs + "IncludedNote",
                new XElement(RamNs + "Content", invoice.CorrectionReason),
                new XElement(RamNs + "SubjectCode", "AAI")));

        if (!string.IsNullOrWhiteSpace(invoice.Notes))
            document.Add(new XElement(RamNs + "IncludedNote", new XElement(RamNs + "Content", invoice.Notes)));

        return document;
    }

    private static XElement DateElement(DateOnly date) =>
        new(RamNs + "IssueDateTime", DateTimeStringElement(date));

    private static XElement DateTimeStringElement(DateTime utcDate)
    {
        var dateTime = new XElement(UdtNs + "DateTimeString", utcDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        dateTime.Add(new XAttribute("format", "102"));

        return dateTime;
    }

    private static XElement DateTimeStringElement(DateOnly date)
    {
        var dateTime = new XElement(UdtNs + "DateTimeString", date.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        dateTime.Add(new XAttribute("format", "102"));

        return dateTime;
    }

    // ------------------------------------------------------------------ lines

    private static IEnumerable<XElement> BuildLines(Invoice invoice, InvoiceCalculationResult calculation)
    {
        var resultsByPosition = calculation.Lines.ToDictionary(line => line.Position);

        foreach (InvoiceLine line in invoice.Lines.OrderBy(l => l.Position))
        {
            if (!resultsByPosition.TryGetValue(line.Position, out LineCalculationResult? result))
                throw new ArgumentException(
                    $"The calculation result has no line for position {line.Position}; it must be the result of InvoiceCalculator.Calculate for this invoice.",
                    nameof(calculation));

            yield return new XElement(RamNs + "IncludedSupplyChainTradeLineItem",
                new XElement(RamNs + "AssociatedDocumentLineDocument",
                    new XElement(RamNs + "LineID", line.Position.ToString(CultureInfo.InvariantCulture))),
                BuildTradeProduct(line),
                new XElement(RamNs + "SpecifiedLineTradeAgreement",
                    // Net price only (BT-146/147): magnitude in the price, sign carried by BilledQuantity.
                    new XElement(RamNs + "NetPriceProductTradePrice",
                        new XElement(RamNs + "ChargeAmount", Format(Math.Abs(line.NetUnitPrice), 4)))),
                BuildLineDelivery(line),
                BuildLineSettlement(line, result));
        }
    }

    /// <summary>Line delivery block: billed quantity plus the optional line-level delivery date (BT-X-85) when set.</summary>
    private static XElement BuildLineDelivery(InvoiceLine line)
    {
        List<XElement> children = [QuantityElement(BilledQuantity(line), line.UnitCode)];

        if (line.PerformanceDate is { } linePerformanceDate)
            children.Add(new XElement(RamNs + "ActualDeliverySupplyChainEvent",
                new XElement(RamNs + "OccurrenceDateTime", DateTimeStringElement(linePerformanceDate.ToDateTime(TimeOnly.MinValue)))));

        return new XElement(RamNs + "SpecifiedLineTradeDelivery", children);
    }

    private static XElement BuildTradeProduct(InvoiceLine line)
    {
        var product = new XElement(RamNs + "SpecifiedTradeProduct", new XElement(RamNs + "Name", line.Description));
        if (!string.IsNullOrWhiteSpace(line.Detail))
            product.Add(new XElement(RamNs + "Description", line.Detail));
        return product;
    }

    /// <summary>
    /// Credit-note sign normalization (checklist §3): the quantity magnitude times the sign of
    /// (quantity × price), so for credit notes the quantity is negative and the unit price stays positive.
    /// </summary>
    private static decimal BilledQuantity(InvoiceLine line)
    {
        decimal sign = line.Quantity * line.NetUnitPrice < 0m ? -1m : 1m;
        return Math.Abs(line.Quantity) * sign;
    }

    private static XElement QuantityElement(decimal quantity, string unitCode)
    {
        var quantityElement = new XElement(RamNs + "BilledQuantity", Format(quantity, 4));
        quantityElement.Add(new XAttribute("unitCode", unitCode));

        return quantityElement;
    }

    private static XElement BuildLineSettlement(InvoiceLine line, LineCalculationResult result)
    {
        // BT-120 lives on the document-level VAT breakdown only (BR-E/AE/G/IC-10 match the header
        // ApplicableTradeTax); line-level ApplicableTradeTax carries just category + rate.
        var settlement = new XElement(RamNs + "SpecifiedLineTradeSettlement",
            new XElement(RamNs + "ApplicableTradeTax",
                new XElement(RamNs + "TypeCode", "VAT"),
                new XElement(RamNs + "CategoryCode", line.VatCategory.ToCode()),
                new XElement(RamNs + "RateApplicablePercent", Format(line.VatRate, 2))));

        foreach (AdjustmentResult adjustment in result.Adjustments)
            settlement.Add(BuildLineAdjustment(adjustment));

        settlement.Add(new XElement(RamNs + "SpecifiedTradeSettlementLineMonetarySummation",
            new XElement(RamNs + "LineTotalAmount", Format(result.NetAmount, 2))));

        return settlement;
    }

    private static XElement BuildLineAdjustment(AdjustmentResult adjustment)
    {
        // The profile XSD requires ActualAmount on every TradeAllowanceCharge; for percent-type
        // adjustments CalculationPercent (magnitude — the sign lives in ChargeIndicator and
        // ActualAmount) and the signed ActualAmount are both emitted.
        var children = new List<object> { ChargeIndicatorElement(adjustment.IsCharge) };
        if (adjustment.Percent is not null)
            children.Add(new XElement(RamNs + "CalculationPercent", Format(Math.Abs(adjustment.Percent.Value), 2)));
        children.Add(new XElement(RamNs + "ActualAmount", Format(adjustment.ActualAmount, 2)));
        if (!string.IsNullOrWhiteSpace(adjustment.Reason))
            children.Add(new XElement(RamNs + "Reason", adjustment.Reason));

        return new XElement(RamNs + "SpecifiedTradeAllowanceCharge", children);
    }

    // ------------------------------------------------------------------ header agreement / delivery

    private static XElement BuildHeaderAgreement(Invoice invoice)
    {
        var seller = new XElement(RamNs + "SellerTradeParty",
            new XElement(RamNs + "Name", invoice.SellerName),
            AddressElement(invoice.SellerZipCode, JoinStreet(invoice.SellerStreet, invoice.SellerHouseNumber), invoice.SellerCity, invoice.SellerCountryCode));
        if (!string.IsNullOrWhiteSpace(invoice.SellerTaxNumber))
            seller.Add(TaxRegistrationElement("FC", invoice.SellerTaxNumber));
        if (!string.IsNullOrWhiteSpace(invoice.SellerVatId))
            seller.Add(TaxRegistrationElement("VA", invoice.SellerVatId));

        var buyer = new XElement(RamNs + "BuyerTradeParty",
            new XElement(RamNs + "Name", invoice.BuyerName),
            AddressElement(invoice.BuyerZipCode, JoinStreet(invoice.BuyerStreet, invoice.BuyerHouseNumber), invoice.BuyerCity, invoice.BuyerCountryCode));
        if (!string.IsNullOrWhiteSpace(invoice.BuyerVatId))
            buyer.Add(TaxRegistrationElement("VA", invoice.BuyerVatId));

        var agreement = new XElement(RamNs + "ApplicableHeaderTradeAgreement", seller, buyer);
        if (!string.IsNullOrWhiteSpace(invoice.OrderReference))
            agreement.Add(new XElement(RamNs + "BuyerOrderReferencedDocument",
                new XElement(RamNs + "IssuerAssignedID", invoice.OrderReference)));

        return agreement;
    }

    /// <summary>
    /// The profile XSD requires ApplicableHeaderTradeDelivery (minOccurs=1) while PEPPOL-EN16931-R008
    /// forbids empty elements, so the block must carry content. BT-72 ("the date on which the supply of
    /// goods or services was made or completed" per the spec's usage note) is emitted from the required
    /// performance date (Leistungsdatum); ValidateForIssue guarantees it is set before rendering.
    /// </summary>
    private static XElement BuildHeaderDelivery(Invoice invoice)
    {
        DateTime performanceDate = invoice.PerformanceDate?.ToDateTime(TimeOnly.MinValue)
            ?? throw new InvalidOperationException("Performance date is required for ZUGFeRD output (BT-72).");

        return new(RamNs + "ApplicableHeaderTradeDelivery",
            new XElement(RamNs + "ActualDeliverySupplyChainEvent",
                new XElement(RamNs + "OccurrenceDateTime", DateTimeStringElement(performanceDate))));
    }

    // ------------------------------------------------------------------ header settlement

    private static XElement BuildHeaderSettlement(Invoice invoice, InvoiceCalculationResult calculation)
    {
        var settlement = new XElement(RamNs + "ApplicableHeaderTradeSettlement",
            new XElement(RamNs + "InvoiceCurrencyCode", invoice.Currency));

        if (!string.IsNullOrWhiteSpace(invoice.PaymentMeansCode))
            settlement.Add(BuildPaymentMeans(invoice));

        foreach (VatCategoryResult category in calculation.VatCategories)
        {
            XElement tradeTax = new(RamNs + "ApplicableTradeTax",
                new XElement(RamNs + "CalculatedAmount", Format(category.CalculatedVat, 2)),
                new XElement(RamNs + "TypeCode", "VAT"));
            // BT-120 free-text exemption reason (BR-E/AE/G/IC-10), directly after TypeCode per the
            // CII TradeTaxType sequence (profile XSD). One reason per used category, emitted on
            // that category's VAT breakdown element (BR-S-10/BR-Z-10 forbid it for S/Z).
            string? exemptionReason = invoice.ExemptionReasons
                .FirstOrDefault(e => e.VatCategory == category.Category)?.Reason;
            if (category.Category.RequiresExemptionReason() && !string.IsNullOrWhiteSpace(exemptionReason))
                tradeTax.Add(new XElement(RamNs + "ExemptionReason", exemptionReason.Trim()));
            tradeTax.Add(
                new XElement(RamNs + "BasisAmount", Format(category.TaxBasisAmount, 2)),
                new XElement(RamNs + "CategoryCode", category.Category.ToCode()),
                new XElement(RamNs + "RateApplicablePercent", Format(category.Rate, 2)));
            settlement.Add(tradeTax);
        }

        foreach (XElement documentAdjustment in BuildDocumentAdjustments(invoice, calculation))
            settlement.Add(documentAdjustment);

        // BG-21 payment terms: BT-20 description (with {days} resolved against PaymentTermsDays)
        // and/or BT-9 absolute due date. The block is omitted entirely when neither is set (no
        // empty elements — PEPPOL-EN16931-R008); within it the XSD fixes the order Description
        // first, DueDateDateTime second.
        string? paymentTermsDescription = PaymentTerms.ResolveDaysPlaceholder(invoice.PaymentTermsText, invoice.PaymentTermsDays);
        if (!string.IsNullOrWhiteSpace(paymentTermsDescription) || invoice.DueDate is not null)
        {
            var paymentTerms = new XElement(RamNs + "SpecifiedTradePaymentTerms");
            if (!string.IsNullOrWhiteSpace(paymentTermsDescription))
                paymentTerms.Add(new XElement(RamNs + "Description", paymentTermsDescription));
            if (invoice.DueDate is { } dueDate)
                paymentTerms.Add(new XElement(RamNs + "DueDateDateTime", DateTimeStringElement(dueDate)));
            settlement.Add(paymentTerms);
        }

        settlement.Add(BuildHeaderSummation(invoice, calculation));

        if ((invoice.Kind == InvoiceKind.CreditNote || invoice.Kind == InvoiceKind.Correction)
            && !string.IsNullOrWhiteSpace(invoice.OriginalInvoiceNumber))
        {
            var referencedDocument = new XElement(RamNs + "InvoiceReferencedDocument",
                new XElement(RamNs + "IssuerAssignedID", invoice.OriginalInvoiceNumber));

            // BT-26: issue date of the referenced original invoice, emitted when set (any kind).
            if (invoice.PrecedingInvoiceIssueDate is { } precedingInvoiceIssueDate)
                referencedDocument.Add(FormattedIssueDateTimeElement(precedingInvoiceIssueDate));

            settlement.Add(referencedDocument);
        }

        return settlement;
    }

    /// <summary>
    /// BT-26 inside InvoiceReferencedDocument: qdt:DateTimeString with format 102 (calendar
    /// date, CCYYMMDD). The child is in the QualifiedDataType namespace because the profile
    /// XSD declares elementFormDefault="qualified" (FormattedDateTimeType's local DateTimeString
    /// belongs to its schema's target namespace) — matching the official examples.
    /// </summary>
    private static XElement FormattedIssueDateTimeElement(DateOnly date)
    {
        var dateTimeString = new XElement(QdtNs + "DateTimeString", date.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        dateTimeString.Add(new XAttribute("format", "102"));

        return new XElement(RamNs + "FormattedIssueDateTime", dateTimeString);
    }

    private static XElement BuildPaymentMeans(Invoice invoice)
    {
        var children = new List<object> { new XElement(RamNs + "TypeCode", invoice.PaymentMeansCode!) };
        if (invoice.PaymentMeansCode is "58" or "30")
            children.Add(new XElement(RamNs + "Information", "Bezahlung per SEPA Überweisung"));
        if (!string.IsNullOrWhiteSpace(invoice.SellerIban))
            children.Add(new XElement(RamNs + "PayeePartyCreditorFinancialAccount",
                new XElement(RamNs + "IBANID", invoice.SellerIban)));
        if (!string.IsNullOrWhiteSpace(invoice.SellerBic))
            children.Add(new XElement(RamNs + "PayeeSpecifiedCreditorFinancialInstitution",
                new XElement(RamNs + "BICID", invoice.SellerBic)));

        return new XElement(RamNs + "SpecifiedTradeSettlementPaymentMeans", children);
    }

    /// <summary>
    /// Document-level adjustments: one SpecifiedTradeAllowanceCharge per VAT-category part (E19/X19
    /// pattern). The allocation records carry no percent, so the stored percent is looked up on the
    /// invoice's document-level adjustments, which the calculation engine consumes in the same order.
    /// </summary>
    private static IEnumerable<XElement> BuildDocumentAdjustments(Invoice invoice, InvoiceCalculationResult calculation)
    {
        List<InvoiceAdjustment> entityAdjustments =
            invoice.Adjustments.Where(a => a.LineId is null).ToList();

        for (int i = 0; i < calculation.DocumentAdjustments.Count; i++)
        {
            DocumentAdjustmentAllocation allocation = calculation.DocumentAdjustments[i];
            decimal? percent = i < entityAdjustments.Count ? entityAdjustments[i].Percent : null;

            foreach (DocumentAdjustmentCategoryPart part in allocation.Categories)
            {
                var children = new List<object> { ChargeIndicatorElement(allocation.IsCharge) };
                if (percent is not null)
                    children.Add(new XElement(RamNs + "CalculationPercent", Format(Math.Abs(percent.Value), 2)));
                children.Add(new XElement(RamNs + "BasisAmount", Format(part.BasisAmount, 2)));
                children.Add(new XElement(RamNs + "ActualAmount", Format(part.ActualAmount, 2)));
                if (!string.IsNullOrWhiteSpace(allocation.Reason))
                    children.Add(new XElement(RamNs + "Reason", allocation.Reason));
                children.Add(new XElement(RamNs + "CategoryTradeTax",
                    new XElement(RamNs + "TypeCode", "VAT"),
                    new XElement(RamNs + "CategoryCode", part.Category.ToCode()),
                    new XElement(RamNs + "RateApplicablePercent", Format(part.Rate, 2))));

                yield return new XElement(RamNs + "SpecifiedTradeAllowanceCharge", children);
            }
        }
    }

    private static XElement BuildHeaderSummation(Invoice invoice, InvoiceCalculationResult calculation)
    {
        var summation = new XElement(RamNs + "SpecifiedTradeSettlementHeaderMonetarySummation",
            new XElement(RamNs + "LineTotalAmount", Format(calculation.LineTotalAmount, 2)));

        if (calculation.ChargeTotalAmount != 0m)
            summation.Add(new XElement(RamNs + "ChargeTotalAmount", Format(calculation.ChargeTotalAmount, 2)));
        if (calculation.AllowanceTotalAmount != 0m)
            summation.Add(new XElement(RamNs + "AllowanceTotalAmount", Format(calculation.AllowanceTotalAmount, 2)));

        summation.Add(new XElement(RamNs + "TaxBasisTotalAmount", Format(calculation.TaxBasisTotalAmount, 2)));

        var taxTotal = new XElement(RamNs + "TaxTotalAmount", Format(calculation.TaxTotalAmount, 2));
        taxTotal.Add(new XAttribute("currencyID", invoice.Currency));
        summation.Add(taxTotal);

        summation.Add(new XElement(RamNs + "GrandTotalAmount", Format(calculation.GrandTotalAmount, 2)));

        if (invoice.PrepaidAmount != 0m)
            summation.Add(new XElement(RamNs + "TotalPrepaidAmount", Format(invoice.PrepaidAmount, 2)));

        summation.Add(new XElement(RamNs + "DuePayableAmount", Format(calculation.DuePayableAmount, 2)));
        return summation;
    }

    // ------------------------------------------------------------------ shared element builders

    /// <summary>ChargeIndicator from the adjustment's stored sign (IsCharge = stored value &gt; 0).</summary>
    private static XElement ChargeIndicatorElement(bool isCharge) =>
        new(RamNs + "ChargeIndicator", new XElement(UdtNs + "Indicator", isCharge ? "true" : "false"));

    private static XElement AddressElement(string postcode, string lineOne, string cityName, string countryId) =>
        new(RamNs + "PostalTradeAddress",
            new XElement(RamNs + "PostcodeCode", postcode),
            new XElement(RamNs + "LineOne", lineOne),
            new XElement(RamNs + "CityName", cityName),
            new XElement(RamNs + "CountryID", countryId));

    private static XElement TaxRegistrationElement(string schemeId, string value)
    {
        var id = new XElement(RamNs + "ID", value);
        id.Add(new XAttribute("schemeID", schemeId));

        return new(RamNs + "SpecifiedTaxRegistration", id);
    }

    private static string JoinStreet(string street, string? houseNumber) =>
        string.IsNullOrWhiteSpace(houseNumber) ? street : $"{street} {houseNumber}";

    // ------------------------------------------------------------------ formatting / serialization

    /// <summary>
    /// 4 decimals for unit prices/quantities, 2 for money/percentages; invariant culture and no
    /// negative zero: values that round to zero (e.g. -0.001 at 2 decimals) emit "0.00".
    /// </summary>
    internal static string Format(decimal value, int decimals)
    {
        decimal rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0m)
            return "0." + new string('0', decimals);

        return rounded.ToString($"F{decimals}", CultureInfo.InvariantCulture);
    }

    private static byte[] Render(XDocument document)
    {
        using var stream = new MemoryStream();
        byte[] declaration = Encoding.UTF8.GetBytes(XmlDeclaration);
        stream.Write(declaration, 0, declaration.Length);

        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            OmitXmlDeclaration = true,
            Encoding = new UTF8Encoding(false),
        };

        using (XmlWriter writer = XmlWriter.Create(stream, settings))
            document.Save(writer);

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }
}
