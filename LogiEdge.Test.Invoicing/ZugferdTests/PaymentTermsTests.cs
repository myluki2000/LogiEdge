using System.Globalization;
using System.Xml.Linq;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Zugferd;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>
/// BG-21 payment-terms emission (BT-20 description with {days} resolution + BT-9 due date) and
/// the local-time BT-2 issue date.
/// </summary>
public class PaymentTermsTests
{
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    private static XDocument Render(Invoice invoice)
    {
        (Invoice calculated, LogiEdge.Service.Invoicing.Calculation.InvoiceCalculationResult result) =
            ZugferdTestHelper.Calculate(invoice);
        byte[] xml = ZugferdXmlWriter.Write(calculated, result);
        return XDocument.Load(new MemoryStream(xml));
    }

    private static XElement PaymentTermsBlock(XDocument document) =>
        document.Descendants(Ram + "ApplicableHeaderTradeSettlement").Single()
            .Element(Ram + "SpecifiedTradePaymentTerms")!;

    // --- BT-20/BT-9 variants ---------------------------------------------------

    [Fact]
    public void DueDateFixture_EmitsDescriptionFirstThenDueDateDateTime_Format102()
    {
        (_, XDocument document) = ZugferdFixtures.Render(new ZugferdFixtures.Fixture(
            "due date", "golden_invoice_due_date.xml", ZugferdTestHelper.InvoiceWithDueDate));

        XElement block = PaymentTermsBlock(document);
        Assert.Equal(["Description", "DueDateDateTime"], block.Elements().Select(e => e.Name.LocalName).ToArray());

        // {days} is resolved against PaymentTermsDays at emission (plain string replace).
        Assert.Equal("Zahlbar innerhalb 14 Tagen netto.", block.Element(Ram + "Description")!.Value);

        XElement dueDate = block.Element(Ram + "DueDateDateTime")!.Element(Udt + "DateTimeString")!;
        Assert.Equal("20261215", dueDate.Value);
        Assert.Equal("102", dueDate.Attribute("format")!.Value);
        Assert.Equal(Udt.NamespaceName, dueDate.Name.NamespaceName);
    }

    [Fact]
    public void DaysPlaceholder_StaysUntouched_WhenNoPaymentTermsDays()
    {
        Invoice invoice = ZugferdTestHelper.InvoiceWithDueDate();
        invoice.PaymentTermsDays = null;
        invoice.DueDate = null;

        XDocument document = Render(invoice);

        XElement block = PaymentTermsBlock(document);
        // Pre-issue semantics: the raw placeholder stays visible as a hint, nothing is mangled.
        Assert.Equal("Zahlbar innerhalb {days} Tagen netto.", block.Element(Ram + "Description")!.Value);
        Assert.Null(block.Element(Ram + "DueDateDateTime"));
    }

    [Fact]
    public void DueDateOnly_EmitsBlockWithoutDescription()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.PaymentTermsText = null;
        invoice.DueDate = new DateOnly(2026, 12, 4);

        XDocument document = Render(invoice);

        XElement block = PaymentTermsBlock(document);
        Assert.Equal(["DueDateDateTime"], block.Elements().Select(e => e.Name.LocalName).ToArray());
        Assert.Equal("20261204", block.Element(Ram + "DueDateDateTime")!.Element(Udt + "DateTimeString")!.Value);
    }

    [Fact]
    public void DescriptionOnly_EmitsBlockWithoutDueDate()
    {
        // The existing simple-invoice fixture: text set, no due date.
        (_, XDocument document) = ZugferdFixtures.Render(new ZugferdFixtures.Fixture(
            "simple", "golden_invoice_simple.xml", ZugferdTestHelper.SimpleInvoice));

        XElement block = PaymentTermsBlock(document);
        Assert.Equal(["Description"], block.Elements().Select(e => e.Name.LocalName).ToArray());
    }

    [Fact]
    public void NeitherTextNorDueDate_BlockOmittedEntirely()
    {
        // No empty SpecifiedTradePaymentTerms element (PEPPOL-EN16931-R008); the multi-rate
        // fixture carries no payment terms at all.
        (_, XDocument document) = ZugferdFixtures.Render(new ZugferdFixtures.Fixture(
            "adjustments", "golden_invoice_adjustments.xml", ZugferdTestHelper.MultiRateAdjustmentsInvoice));

        Assert.Empty(document.Descendants(Ram + "SpecifiedTradePaymentTerms"));
    }

    // --- BT-2 local issue date ---------------------------------------------------

    [Fact]
    public void Bt2_EmitsLocalIssueDate_NotRawUtcDate()
    {
        // 23:30 UTC on 2026-11-19: in Berlin (UTC+1) that is already 00:30 on 2026-11-20 —
        // the raw UTC date would emit the previous day (the bug this pins).
        DateTime issuedAtUtc = new(2026, 11, 19, 23, 30, 0, DateTimeKind.Utc);
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.IssuedAtUtc = issuedAtUtc;

        XDocument document = Render(invoice);
        string rendered = document.Descendants(Ram + "IssueDateTime").Single()
            .Element(Udt + "DateTimeString")!.Value;

        string expected = TimeZoneInfo.ConvertTime(issuedAtUtc, TimeZoneInfo.Local).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        Assert.Equal(expected, rendered);

        // When the local date differs from the UTC date, the raw UTC date must NOT be emitted.
        string utcDate = issuedAtUtc.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        if (expected != utcDate)
            Assert.NotEqual(utcDate, rendered);
    }
}
