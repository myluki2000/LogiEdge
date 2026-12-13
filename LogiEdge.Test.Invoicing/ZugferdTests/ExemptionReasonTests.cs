using System.Xml.Linq;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Zugferd;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>
/// BT-120 free-text exemption reason emission (Factur-X BR-E/AE/G/IC-10): the per-category
/// reason is emitted on that category's header VAT breakdown (BG-23) element — positioned
/// after TypeCode (CII TradeTaxType sequence) — and nowhere else (BR-S-10/BR-Z-10 forbid it
/// for S/Z; line-level emission was removed by design).
/// </summary>
public class ExemptionReasonTests
{
    private const string Reason = "Steuerschuldnerschaft des Leistungsempfängers";

    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    private static (byte[] Xml, XDocument Document) Render(Invoice invoice)
    {
        (Invoice calculated, LogiEdge.Service.Invoicing.Calculation.InvoiceCalculationResult calculation) =
            ZugferdTestHelper.Calculate(invoice);
        byte[] xml = ZugferdXmlWriter.Write(calculated, calculation);
        return (xml, XDocument.Load(new MemoryStream(xml)));
    }

    private static int ElementIndex(XElement parent, XNamespace ns, string localName) =>
        parent.Elements().ToList().FindIndex(element => element.Name == ns + localName);

    [Fact]
    public void ReverseCharge_EmitsExemptionReason_OnCategoryElementOnly()
    {
        (_, XDocument document) = Render(ZugferdTestHelper.ReverseChargeInvoice());

        // Category level: the header ApplicableTradeTax for AE carries the reason, zero VAT,
        // and the CII element order (BT-120 sits between TypeCode and CategoryCode).
        XElement headerTax = document.Descendants(Ram + "ApplicableHeaderTradeSettlement")
            .Single()
            .Elements(Ram + "ApplicableTradeTax")
            .Single(tax => tax.Element(Ram + "CategoryCode")!.Value == "AE");
        Assert.Equal("0.00", headerTax.Element(Ram + "CalculatedAmount")!.Value);
        Assert.Equal(Reason, headerTax.Element(Ram + "ExemptionReason")!.Value);
        Assert.True(ElementIndex(headerTax, Ram, "ExemptionReason") > ElementIndex(headerTax, Ram, "TypeCode")
                    && ElementIndex(headerTax, Ram, "ExemptionReason") < ElementIndex(headerTax, Ram, "CategoryCode"),
            "ExemptionReason must sit between TypeCode and CategoryCode (CII TradeTaxType sequence)");

        // Line level: no BT-120 anywhere in the line settlement (document-level design).
        foreach (XElement lineTax in document.Descendants(Rsm + "SupplyChainTradeTransaction")
                     .Descendants(Ram + "SpecifiedLineTradeSettlement")
                     .Elements(Ram + "ApplicableTradeTax"))
            Assert.Null(lineTax.Element(Ram + "ExemptionReason"));
    }

    [Fact]
    public void StandardInvoice_EmitsNoExemptionReason()
    {
        (_, XDocument document) = Render(ZugferdTestHelper.SimpleInvoice());

        Assert.Empty(document.Descendants(Ram + "ExemptionReason"));
    }

    [Fact]
    public void ReasonOnNonExemptionInvoice_IsNeverEmitted()
    {
        // BR-S-10/BR-Z-10 forbid BT-120 for S/Z breakdowns; a reason left on an invoice whose
        // lines are all S must not leak into the XML.
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.ExemptionReasons.Add(new InvoiceExemptionReason { VatCategory = VatCategory.Exempt, Reason = "alter Rest" });

        (_, XDocument document) = Render(invoice);

        Assert.Empty(document.Descendants(Ram + "ExemptionReason"));
    }

    [Fact]
    public void MultipleExemptionCategories_EmitsEachCategorysOwnReason()
    {
        Invoice invoice = ZugferdTestHelper.ReverseChargeInvoice();
        invoice.Lines.Add(new InvoiceLine
        {
            Id = Guid.NewGuid(),
            Position = 2,
            Description = "Exportware Februar",
            Quantity = 5m,
            UnitCode = "H87",
            NetUnitPrice = 80.00m,
            VatRate = 0m,
            VatCategory = VatCategory.Export,
        });
        invoice.ExemptionReasons.Add(new InvoiceExemptionReason { VatCategory = VatCategory.Export, Reason = "Lieferung ausserhalb der EU" });

        (_, XDocument document) = Render(invoice);

        XElement headerTax(VatCategory category) => document
            .Descendants(Ram + "ApplicableHeaderTradeSettlement")
            .Single()
            .Elements(Ram + "ApplicableTradeTax")
            .Single(tax => tax.Element(Ram + "CategoryCode")!.Value == category.ToCode());

        Assert.Equal("Steuerschuldnerschaft des Leistungsempfängers", headerTax(VatCategory.ReverseCharge).Element(Ram + "ExemptionReason")!.Value);
        Assert.Equal("Lieferung ausserhalb der EU", headerTax(VatCategory.Export).Element(Ram + "ExemptionReason")!.Value);
    }

    [Fact]
    public void ReverseChargeInvoice_ValidatesAgainstProfileXsd()
    {
        (byte[] xml, _) = Render(ZugferdTestHelper.ReverseChargeInvoice());

        List<string> errors = XsdValidationTests.Validate(xml);
        Assert.Empty(errors);
    }
}
