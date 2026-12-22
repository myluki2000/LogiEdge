using LogiEdge.Service.Invoicing.Services;

namespace LogiEdge.Test.Invoicing.ServiceTests;

public class InvoiceNumberFormatterTests
{
    [Fact]
    public void Format_DefaultPattern_ZeroPadsSequence()
    {
        Assert.Equal("RE-2026-0001", InvoiceNumberFormatter.Format("RE-{yyyy}-####", 1, new DateTime(2026, 11, 28)));
        Assert.Equal("RE-2026-0424", InvoiceNumberFormatter.Format("RE-{yyyy}-####", 424, new DateTime(2026, 3, 5)));
    }

    [Fact]
    public void Format_SupportsYyAndMmPlaceholders()
    {
        Assert.Equal("ACME-26/11-00042", InvoiceNumberFormatter.Format("ACME-{yy}/{MM}-#####", 42, new DateTime(2026, 11, 28)));
    }

    [Fact]
    public void Format_WithoutHashRun_IgnoresSequence()
    {
        Assert.Equal("NR-2026", InvoiceNumberFormatter.Format("NR-{yyyy}", 99, new DateTime(2026, 7, 1)));
    }

    [Fact]
    public void Format_SequenceOverflowingWidth_KeepsAllDigits()
    {
        Assert.Equal("X-12345", InvoiceNumberFormatter.Format("X-##", 12345, new DateTime(2026, 1, 1)));
    }

    [Fact]
    public void Format_EmptyPattern_Throws()
    {
        Assert.Throws<ArgumentException>(() => InvoiceNumberFormatter.Format("", 1, DateTime.UtcNow));
        Assert.Throws<ArgumentException>(() => InvoiceNumberFormatter.Format("   ", 1, DateTime.UtcNow));
    }
}
