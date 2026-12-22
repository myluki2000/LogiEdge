using System.IO;
using System.Xml.Linq;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Zugferd;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>BT-72 (actual delivery date) sourcing: the required performance date, no fallback.</summary>
public class DeliveryDateTests
{
    private static string RenderBt72(Invoice invoice)
    {
        (invoice, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);
        byte[] xml = ZugferdXmlWriter.Write(invoice, calculation);
        XDocument document = XDocument.Load(new MemoryStream(xml));

        return document.Descendants()
            .First(element => element.Name.LocalName == "OccurrenceDateTime")
            .Descendants()
            .Single(element => element.Name.LocalName == "DateTimeString")
            .Value;
    }

    [Fact]
    public void Bt72_Uses_PerformanceDate_When_Set()
    {
        // Fixture: performance 2026-11-18, issue date 2026-11-20.
        Assert.Equal("20261118", RenderBt72(ZugferdTestHelper.SimpleInvoice()));
    }

    [Fact]
    public void Bt72_Throws_When_PerformanceDate_Missing()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.PerformanceDate = null;

        Assert.Throws<InvalidOperationException>(() => RenderBt72(invoice));
    }
}
