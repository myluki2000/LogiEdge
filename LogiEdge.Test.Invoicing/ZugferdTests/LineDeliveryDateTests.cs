using System.Globalization;
using System.IO;
using System.Xml.Linq;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Zugferd;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>BT-X-85 (line-level actual delivery date): emitted only when the line has a performance date.</summary>
public class LineDeliveryDateTests
{
    private static XDocument Render(Invoice invoice)
    {
        (invoice, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);
        byte[] xml = ZugferdXmlWriter.Write(invoice, calculation);

        return XDocument.Load(new MemoryStream(xml));
    }

    private static XElement LineItemWithPosition(XDocument document, int position) =>
        document.Descendants()
            .Where(element => element.Name.LocalName == "IncludedSupplyChainTradeLineItem")
            .Single(item => item.Elements().Any(child =>
                child.Name.LocalName == "AssociatedDocumentLineDocument" &&
                child.Elements().Any(lineId => lineId.Name.LocalName == "LineID" &&
                    lineId.Value == position.ToString(CultureInfo.InvariantCulture))));

    [Fact]
    public void BtX85_Emits_Line_OccurrenceDateTime_When_PerformanceDate_Set()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.Lines[0].PerformanceDate = new DateOnly(2026, 11, 17);

        XDocument document = Render(invoice);
        XElement lineItem = LineItemWithPosition(document, 1);

        // Path: SpecifiedLineTradeDelivery > ActualDeliverySupplyChainEvent > OccurrenceDateTime > DateTimeString.
        XElement dateTimeString = lineItem
            .Descendants()
            .Single(element => element.Name.LocalName == "SpecifiedLineTradeDelivery")
            .Descendants()
            .Single(element => element.Name.LocalName == "ActualDeliverySupplyChainEvent")
            .Descendants()
            .Single(element => element.Name.LocalName == "OccurrenceDateTime")
            .Descendants()
            .Single(element => element.Name.LocalName == "DateTimeString");

        Assert.Equal("20261117", dateTimeString.Value);
        Assert.Equal("102", dateTimeString.Attribute("format")?.Value);
    }

    [Fact]
    public void BtX85_Omits_Line_Delivery_Event_When_PerformanceDate_Null()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice(); // line dates stay null

        XDocument document = Render(invoice);
        IEnumerable<XElement> lineItems = document.Descendants()
            .Where(element => element.Name.LocalName == "IncludedSupplyChainTradeLineItem");

        Assert.Equal(2, lineItems.Count());
        foreach (XElement lineItem in lineItems)
        {
            XElement delivery = lineItem.Descendants().Single(element => element.Name.LocalName == "SpecifiedLineTradeDelivery");
            Assert.DoesNotContain(delivery.Elements(), element => element.Name.LocalName == "ActualDeliverySupplyChainEvent");
        }
    }

    [Fact]
    public void BtX85_Line_Delivery_Date_Validates_Against_Extended_Xsd()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.Lines[0].PerformanceDate = new DateOnly(2026, 11, 17);

        (invoice, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);
        byte[] xml = ZugferdXmlWriter.Write(invoice, calculation);

        List<string> errors = XsdValidationTests.Validate(xml);
        if (errors.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine, errors));
    }
}
