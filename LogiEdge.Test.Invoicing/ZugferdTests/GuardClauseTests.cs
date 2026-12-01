using LogiEdge.Service.Invoicing.Zugferd;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

public class GuardClauseTests
{
    [Fact]
    public void Write_Throws_When_Number_Missing()
    {
        var (invoice, calculation) = ZugferdTestHelper.Calculate(ZugferdTestHelper.SimpleInvoice());
        invoice.Number = null;

        Assert.Throws<ArgumentException>(() => ZugferdXmlWriter.Write(invoice, calculation));
    }

    [Fact]
    public void Write_Throws_When_IssuedAtUtc_Missing()
    {
        var (invoice, calculation) = ZugferdTestHelper.Calculate(ZugferdTestHelper.SimpleInvoice());
        invoice.IssuedAtUtc = null;

        Assert.Throws<ArgumentException>(() => ZugferdXmlWriter.Write(invoice, calculation));
    }
}
