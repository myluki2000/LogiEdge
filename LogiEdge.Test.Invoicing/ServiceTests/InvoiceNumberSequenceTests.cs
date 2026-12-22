using LogiEdge.Service.Invoicing.Services;

namespace LogiEdge.Test.Invoicing.ServiceTests;

/// <summary>
/// Pins the yearly-restart rules of the fortlaufende invoice numbering (see
/// InvoiceIssuingService.ResolveNextSequence): the series restarts at 1 at the year change,
/// 0 is never reused, and legacy rows without a SequenceYear keep their current series.
/// The restart applies only when the range's numbering pattern carries a year placeholder
/// ({yyyy}/{yy} → resetsYearly: true); a year-less pattern (e.g. "RE-####") never resets (audit M1).
/// </summary>
public class InvoiceNumberSequenceTests
{
    [Fact]
    public void FreshSettings_StartAtOne_NotZero()
    {
        // A fresh system (Sequence 0, no year yet) must issue ...0001, never ...0000.
        Assert.Equal(1, InvoiceIssuingService.ResolveNextSequence(currentSequence: 0, sequenceYear: null, issueYear: 2026, resetsYearly: true));
    }

    [Fact]
    public void LegacySeriesWithoutYear_ContinuesUntouched()
    {
        // Rows written before the SequenceYear column existed must NOT restart mid-year — that
        // would collide with the numbers of documents already issued this year.
        Assert.Equal(123, InvoiceIssuingService.ResolveNextSequence(currentSequence: 123, sequenceYear: null, issueYear: 2026, resetsYearly: true));
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(0, 1)] // manual reset to 0 mid-year: 0000 must not be reused either
    public void SameYear_ContinuesButNeverZero(long current, long expected)
    {
        Assert.Equal(expected, InvoiceIssuingService.ResolveNextSequence(currentSequence: current, sequenceYear: 2026, issueYear: 2026, resetsYearly: true));
    }

    [Fact]
    public void YearChange_RestartsAtOne()
    {
        Assert.Equal(1, InvoiceIssuingService.ResolveNextSequence(currentSequence: 123, sequenceYear: 2025, issueYear: 2026, resetsYearly: true));
    }

    [Theory]
    [InlineData(123, 2025)]
    [InlineData(123, 2024)] // any older stored year: still no reset without a year placeholder
    public void YearChange_WithoutYearPlaceholder_DoesNotReset(long current, long storedYear)
    {
        // "RE-####" carries no year placeholder: a reset would replay last year's first number
        // (collision on the unique index — audit M1). The series simply keeps counting.
        Assert.Equal(current, InvoiceIssuingService.ResolveNextSequence(
            currentSequence: current, sequenceYear: (int)storedYear, issueYear: 2026, resetsYearly: false));
    }

    [Theory]
    [InlineData(0, 1)]  // fresh: first number ends in 0001
    [InlineData(42, 42)]
    public void WithoutYearPlaceholder_NeverZero(long current, long expected)
    {
        Assert.Equal(expected, InvoiceIssuingService.ResolveNextSequence(
            currentSequence: current, sequenceYear: null, issueYear: 2026, resetsYearly: false));
    }
}
