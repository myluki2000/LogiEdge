using LogiEdge.Service.Invoicing.Services;

namespace LogiEdge.Test.Invoicing.ServiceTests;

/// <summary>
/// Pins the yearly-restart rules of the fortlaufende invoice numbering (see
/// InvoiceIssuingService.ResolveNextSequence): the series restarts at 1 at the year change,
/// 0 is never reused, and legacy rows without a SequenceYear keep their current series.
/// </summary>
public class InvoiceNumberSequenceTests
{
    [Fact]
    public void FreshSettings_StartAtOne_NotZero()
    {
        // A fresh system (Sequence 0, no year yet) must issue ...0001, never ...0000.
        Assert.Equal(1, InvoiceIssuingService.ResolveNextSequence(currentSequence: 0, sequenceYear: null, issueYear: 2026));
    }

    [Fact]
    public void LegacySeriesWithoutYear_ContinuesUntouched()
    {
        // Rows written before the SequenceYear column existed must NOT restart mid-year — that
        // would collide with the numbers of documents already issued this year.
        Assert.Equal(123, InvoiceIssuingService.ResolveNextSequence(currentSequence: 123, sequenceYear: null, issueYear: 2026));
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(0, 1)] // manual reset to 0 mid-year: 0000 must not be reused either
    public void SameYear_ContinuesButNeverZero(long current, long expected)
    {
        Assert.Equal(expected, InvoiceIssuingService.ResolveNextSequence(currentSequence: current, sequenceYear: 2026, issueYear: 2026));
    }

    [Fact]
    public void YearChange_RestartsAtOne()
    {
        Assert.Equal(1, InvoiceIssuingService.ResolveNextSequence(currentSequence: 123, sequenceYear: 2025, issueYear: 2026));
    }
}
