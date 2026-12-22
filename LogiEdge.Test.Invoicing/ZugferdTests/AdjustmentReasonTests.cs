using System.Xml.Linq;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Zugferd;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>
/// BT-112/BT-135 adjustment reason emission: an adjustment without a reason must not emit an
/// empty &lt;ram:Reason/&gt; element (PEPPOL-EN16931-R008), at line level and at document
/// level; a non-blank reason is still emitted unchanged.
/// </summary>
public class AdjustmentReasonTests
{
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    private static XDocument Render(Invoice invoice)
    {
        (Invoice calculated, LogiEdge.Service.Invoicing.Calculation.InvoiceCalculationResult calculation) =
            ZugferdTestHelper.Calculate(invoice);
        byte[] xml = ZugferdXmlWriter.Write(calculated, calculation);
        return XDocument.Load(new MemoryStream(xml));
    }

    /// <summary>
    /// MultiRateAdjustmentsInvoice with every adjustment's reason replaced. A document-level
    /// adjustment spans one VAT-category part, so its reason is emitted once per part (the
    /// percent allowance without VatRate splits across 19% + 7% → two elements).
    /// </summary>
    private static Invoice MultiRateAdjustmentsWithReasons(string lineOneReason, string lineTwoReason,
        string documentPercentReason, string documentChargeReason)
    {
        Invoice invoice = ZugferdTestHelper.MultiRateAdjustmentsInvoice();
        invoice.Lines.Single(line => line.Position == 1).Adjustments.Single().Reason = lineOneReason;
        invoice.Lines.Single(line => line.Position == 2).Adjustments.Single().Reason = lineTwoReason;
        invoice.Adjustments.Single(adjustment => adjustment.Percent is not null).Reason = documentPercentReason;
        invoice.Adjustments.Single(adjustment => adjustment.Amount is not null).Reason = documentChargeReason;
        return invoice;
    }

    [Fact]
    public void BlankAdjustmentReason_EmitsNoReasonElement()
    {
        // Line-level and document-level adjustments carry blank reasons ("" and whitespace):
        // the Reason element must be omitted entirely on every SpecifiedTradeAllowanceCharge.
        Invoice invoice = MultiRateAdjustmentsWithReasons("", "   ", "\t", "");

        XDocument document = Render(invoice);

        foreach (XElement allowanceCharge in document.Descendants(Ram + "SpecifiedTradeAllowanceCharge"))
            Assert.Null(allowanceCharge.Element(Ram + "Reason"));
    }

    [Fact]
    public void NonBlankAdjustmentReason_StillEmitted()
    {
        Invoice invoice = MultiRateAdjustmentsWithReasons("Mengenrabatt", "Verpackung", "Sondernachlass", "Versandkosten");

        XDocument document = Render(invoice);

        Assert.Equal(
            ["Mengenrabatt", "Sondernachlass", "Sondernachlass", "Verpackung", "Versandkosten"],
            document.Descendants(Ram + "Reason").Select(reason => reason.Value).OrderBy(reason => reason));
    }

    [Fact]
    public void MixedBlankAndFilledReasons_EmitsOnlyFilledOnes()
    {
        Invoice invoice = MultiRateAdjustmentsWithReasons(" ", "Verpackung", "Sondernachlass", "");

        XDocument document = Render(invoice);

        Assert.Equal(["Sondernachlass", "Sondernachlass", "Verpackung"],
            document.Descendants(Ram + "Reason").Select(reason => reason.Value).OrderBy(reason => reason));
    }

    [Fact]
    public void BlankAdjustmentReason_ValidatesAgainstProfileXsd()
    {
        Invoice invoice = MultiRateAdjustmentsWithReasons("", "", "", "");

        (Invoice calculated, LogiEdge.Service.Invoicing.Calculation.InvoiceCalculationResult calculation) =
            ZugferdTestHelper.Calculate(invoice);
        byte[] xml = ZugferdXmlWriter.Write(calculated, calculation);

        List<string> errors = XsdValidationTests.Validate(xml);
        Assert.Empty(errors);
    }
}
