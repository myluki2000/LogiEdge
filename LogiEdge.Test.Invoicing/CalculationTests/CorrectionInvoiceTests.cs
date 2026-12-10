using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

/// <summary>
/// Correction (384) engine rules: lenient line signs (base != 0, no direction constraint — D15),
/// document-level adjustment conventions on a net-negative correction (docSign stays +1, the
/// stored sign carries the kind — D16), the PrepaidAmount negation that makes DuePayable offset,
/// and the mirror-invariant pin for the corrected D2 rule (quantity and absolute Amount flipped,
/// Percent carried over unchanged).
/// </summary>
public class CorrectionInvoiceTests
{
    [Fact]
    public void Correction_WithPositiveLine_IsValid()
    {
        // Use case C (pure addition): positive lines are the canonical content of a correction.
        InvoiceCalculationResult result = InvoiceCalculator.Calculate(CalculationTestHelpers.Correction(
            CalculationTestHelpers.Line(1, 2m, 100.00m, 19m)));

        CalculationTestHelpers.AssertTotalsIdentity(result);
        LineCalculationResult line = Assert.Single(result.Lines);
        Assert.Equal(200.00m, line.BaseAmount);
        Assert.Equal(200.00m, line.NetAmount);
        Assert.Equal(238.00m, result.GrandTotalAmount);
    }

    [Fact]
    public void Correction_WithNegativeLine_IsValid()
    {
        // Use cases A/B (mirror/storno): negative lines cancel out positions of the original.
        InvoiceCalculationResult result = InvoiceCalculator.Calculate(CalculationTestHelpers.Correction(
            CalculationTestHelpers.Line(1, -2m, 100.00m, 19m)));

        CalculationTestHelpers.AssertTotalsIdentity(result);
        LineCalculationResult line = Assert.Single(result.Lines);
        Assert.Equal(-200.00m, line.BaseAmount);
        Assert.Equal(-200.00m, line.NetAmount);
        Assert.Equal(-238.00m, result.GrandTotalAmount);
        Assert.Equal(-238.00m, result.DuePayableAmount);
    }

    [Fact]
    public void Correction_WithMixedLines_IsValid()
    {
        // A mirror of an original containing negative lines has positive mirror lines —
        // positive and negative content in one correction must all validate.
        InvoiceCalculationResult result = InvoiceCalculator.Calculate(CalculationTestHelpers.Correction(
            CalculationTestHelpers.Line(1, 2m, 100.00m, 19m),
            CalculationTestHelpers.Line(2, -1m, 50.00m, 19m)));

        CalculationTestHelpers.AssertTotalsIdentity(result);
        Assert.Equal([200.00m, -50.00m], result.Lines.Select(line => line.NetAmount));
        Assert.Equal(150.00m, result.LineTotalAmount);
        Assert.Equal(178.50m, result.GrandTotalAmount); // 150.00 + 28.50
    }

    [Fact]
    public void Correction_WithZeroBaseLine_Throws()
    {
        // The only sign rule left for corrections: the base amount must not be zero.
        InvoiceCalculationInput input = CalculationTestHelpers.Correction(
            CalculationTestHelpers.Line(1, 2m, 100.00m, 19m),
            CalculationTestHelpers.Line(2, 0m, 50.00m, 19m));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 2", exception.Message);
        Assert.Contains("Correction", exception.Message);
    }

    [Fact]
    public void Correction_LineValidation_ContrastWithInvoiceAndCreditNoteRules()
    {
        // The correction branch is the ONLY difference: the same content that an invoice or a
        // credit note rejects (their >0 / <0 rules are untouched) validates as a correction.
        LineCalculationInput negativeBase = CalculationTestHelpers.Line(1, -2m, 100.00m, 19m);

        InvoiceCalculationResult asCorrection = InvoiceCalculator.Calculate(CalculationTestHelpers.Correction(negativeBase));
        Assert.Equal(-200.00m, Assert.Single(asCorrection.Lines).NetAmount);

        InvoiceCalculationException asInvoice = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(CalculationTestHelpers.Invoice(negativeBase)));
        Assert.Contains("position 1", asInvoice.Message);
        Assert.Contains("Invoice", asInvoice.Message);

        LineCalculationInput positiveBase = CalculationTestHelpers.Line(1, 2m, 100.00m, 19m);

        InvoiceCalculationResult asCorrectionPositive = InvoiceCalculator.Calculate(CalculationTestHelpers.Correction(positiveBase));
        Assert.Equal(200.00m, Assert.Single(asCorrectionPositive.Lines).NetAmount);

        InvoiceCalculationException asCreditNote = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(CalculationTestHelpers.CreditNote(positiveBase)));
        Assert.Contains("position 1", asCreditNote.Message);
        Assert.Contains("CreditNote", asCreditNote.Message);
    }

    [Fact]
    public void Correction_DocumentLevelAbsoluteAdjustments_FollowSignConventionOnNegativeTotals()
    {
        // Net-negative correction (mirror-style line) with an absolute charge AND an absolute
        // allowance. docSign stays +1 for corrections: the stored sign carries the kind, the
        // emitted ActualAmount is |value| * docSign (positive magnitudes, indicator from sign).
        InvoiceCalculationInput input = new(
            InvoiceKind.Correction, "EUR", 0m,
            new[] { CalculationTestHelpers.Line(1, -2m, 100.00m, 19m) },
            new[]
            {
                CalculationTestHelpers.Charge(amount: 50.00m, reason: "Versand", vatRate: 19m),
                CalculationTestHelpers.Allowance(amount: 20.00m, reason: "Skonto", vatRate: 19m),
            });

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        // Charge: contribution +50, emitted |50| * docSign(+1) = +50, indicator from stored sign.
        var charge = result.DocumentAdjustments[0];
        Assert.True(charge.IsCharge);
        Assert.Equal(50.00m, charge.TotalActualAmount);
        var chargePart = Assert.Single(charge.Categories);
        Assert.Equal(-200.00m, chargePart.BasisAmount); // the category's signed line-net sum
        Assert.Equal(50.00m, chargePart.ActualAmount);

        // Allowance (stored -20): contribution -20 reduces the negative basis further, the
        // emitted value is the positive magnitude with the indicator false.
        var allowance = result.DocumentAdjustments[1];
        Assert.False(allowance.IsCharge);
        Assert.Equal(20.00m, allowance.TotalActualAmount);
        var allowancePart = Assert.Single(allowance.Categories);
        Assert.Equal(-200.00m, allowancePart.BasisAmount);
        Assert.Equal(20.00m, allowancePart.ActualAmount);

        // Header sums: AllowanceTotal = -(-20) = +20, ChargeTotal = +50 (docSign convention).
        Assert.Equal(20.00m, result.AllowanceTotalAmount);
        Assert.Equal(50.00m, result.ChargeTotalAmount);

        // Tax base -200 - 20 + 50 = -170; VAT Round2(-170 * 19 / 100) = -32.30.
        VatCategoryResult category = Assert.Single(result.VatCategories);
        Assert.Equal(-170.00m, category.TaxBasisAmount);
        Assert.Equal(-32.30m, category.CalculatedVat);
        Assert.Equal(-170.00m, result.TaxBasisTotalAmount);
        Assert.Equal(-202.30m, result.GrandTotalAmount);
    }

    [Fact]
    public void Correction_DocumentLevelPercentAdjustment_OnNegativeBases_ContributesWithStoredSign()
    {
        // Percent contributions are base * Percent / 100 — on a negative base a positive stored
        // percent yields a NEGATIVE contribution while the emitted ActualAmount stays |V| * docSign.
        InvoiceCalculationInput input = new(
            InvoiceKind.Correction, "EUR", 0m,
            new[] { CalculationTestHelpers.Line(1, -1m, 100.00m, 19m) },
            new[] { CalculationTestHelpers.Charge(percent: 10m, reason: "Zuschlag") });

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        var allocation = Assert.Single(result.DocumentAdjustments);
        Assert.True(allocation.IsCharge); // stored percent positive
        Assert.Equal(10.00m, allocation.TotalActualAmount); // Round2(-100 * 10 / 100) = -10 -> |−10| * docSign(+1)
        var part = Assert.Single(allocation.Categories);
        Assert.Equal(-100.00m, part.BasisAmount);
        Assert.Equal(10.00m, part.ActualAmount);

        // The contribution -10 lands in ChargeTotalAmount (stored sign selects the kind) and
        // drags the negative tax base further down: -100 - 0 + (-10) = -110.
        Assert.Equal(0m, result.AllowanceTotalAmount);
        Assert.Equal(-10.00m, result.ChargeTotalAmount);
        Assert.Equal(-110.00m, result.TaxBasisTotalAmount);

        VatCategoryResult category = Assert.Single(result.VatCategories);
        Assert.Equal(-110.00m, category.TaxBasisAmount);
        Assert.Equal(-20.90m, category.CalculatedVat); // Round2(-110 * 19 / 100)
        Assert.Equal(-130.90m, result.GrandTotalAmount);
    }

    [Fact]
    public void Correction_NegatedPrepaidAmount_OffsetsDuePayableExactly()
    {
        // Source invoice: GT 1000, PP 500 -> DP 500. The mirror negates GT and PP, so
        // DuePayable offsets exactly: -1000 - (-500) = -500.
        InvoiceCalculationResult invoice = InvoiceCalculator.Calculate(new(
            InvoiceKind.Invoice, "EUR", 500m,
            new[] { CalculationTestHelpers.Line(1, 1m, 1000.00m, 0m, VatCategory.Zero) },
            Array.Empty<AdjustmentCalculationInput>()));

        LineCalculationInput[] mirrorLines =
        {
            CalculationTestHelpers.Line(1, -1m, 1000.00m, 0m, VatCategory.Zero),
        };

        InvoiceCalculationResult mirror = InvoiceCalculator.Calculate(new(
            InvoiceKind.Correction, "EUR", -500m, mirrorLines, Array.Empty<AdjustmentCalculationInput>()));

        CalculationTestHelpers.AssertTotalsIdentity(invoice);
        CalculationTestHelpers.AssertTotalsIdentity(mirror);

        Assert.Equal(1000.00m, invoice.GrandTotalAmount);
        Assert.Equal(500.00m, invoice.DuePayableAmount);
        Assert.Equal(-1000.00m, mirror.GrandTotalAmount);
        Assert.Equal(-500.00m, mirror.DuePayableAmount);

        // Without the PrepaidAmount negation the mirror would NOT offset (pitfall: -1000 - 500).
        InvoiceCalculationResult wrongPrepaidSign = InvoiceCalculator.Calculate(new(
            InvoiceKind.Correction, "EUR", 500m, mirrorLines, Array.Empty<AdjustmentCalculationInput>()));
        Assert.Equal(-1500.00m, wrongPrepaidSign.DuePayableAmount);
    }

    [Fact]
    public void Correction_MirrorOfMixedStructureInvoice_NegatesEveryLineNetAndAllDocumentTotals()
    {
        // Source with every structure at once: a plain line, a line with a line-level absolute
        // adjustment, a line with a line-level percent adjustment, doc-level absolute charge AND
        // allowance, and a doc-level percent adjustment.
        //
        //   L1: 2 x 100.00 @19%                      -> base 200, net 200
        //   L2: 1 x 220.00 @19%, line allowance -20  -> base 220, net 200
        //   L3: 1 x 100.00 @7%,  line percent +20%   -> base 100, V = 20.00, net 120
        //   doc: charge +20 @19%, allowance -12 @7%, percent -5%
        //        percent parts: Round2(400 * -5 / 100) = -20.00 and Round2(120 * -5 / 100) = -6.00
        //
        // The mirror follows the CORRECTED D2 rule: quantity sign flipped, adjustment Amounts
        // sign flipped, Percents carried over UNCHANGED (the flipped base already negates the
        // percent contribution — flipping the percent too would double-negate), PrepaidAmount
        // negated. All rounding in this fixture is exact; Round2 AwayFromZero is sign-symmetric
        // anyway, so the negation holds regardless of rounding direction.
        LineCalculationInput[] sourceLines =
        {
            CalculationTestHelpers.Line(1, 2m, 100.00m, 19m),
            CalculationTestHelpers.Line(2, 1m, 220.00m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Allowance(amount: 20.00m, reason: "Skonto")),
            CalculationTestHelpers.Line(3, 1m, 100.00m, 7m, VatCategory.Standard,
                CalculationTestHelpers.Charge(percent: 20m, reason: "Zuschlag")),
        };
        AdjustmentCalculationInput[] sourceDocAdjustments =
        {
            CalculationTestHelpers.Charge(amount: 20.00m, reason: "Versand", vatRate: 19m),
            CalculationTestHelpers.Allowance(amount: 12.00m, reason: "Mengenrabatt", vatRate: 7m),
            CalculationTestHelpers.Allowance(percent: 5m, reason: "Sondernachlass"),
        };

        static LineCalculationInput MirrorLine(LineCalculationInput line) => new(
            line.Position, -line.Quantity, line.NetUnitPrice, line.VatRate, line.VatCategory,
            [.. line.Adjustments.Select(adj => MirrorAdjustment(adj))]);

        static AdjustmentCalculationInput MirrorAdjustment(AdjustmentCalculationInput adjustment) => new(
            adjustment.Amount is null ? null : -adjustment.Amount.Value,
            adjustment.Percent, // carried over unchanged (D2 correction 2026-12-10)
            adjustment.Reason,
            adjustment.VatRate);

        InvoiceCalculationResult source = InvoiceCalculator.Calculate(new(
            InvoiceKind.Invoice, "EUR", 50m, sourceLines, sourceDocAdjustments));
        InvoiceCalculationResult mirror = InvoiceCalculator.Calculate(new(
            InvoiceKind.Correction, "EUR", -50m,
            [.. sourceLines.Select(MirrorLine)],
            [.. sourceDocAdjustments.Select(MirrorAdjustment)]));

        CalculationTestHelpers.AssertTotalsIdentity(source);
        CalculationTestHelpers.AssertTotalsIdentity(mirror);

        // --- the key pin: every line net and every document total is the exact negation -------
        Assert.Equal(source.Lines.Select(line => -line.BaseAmount), mirror.Lines.Select(line => line.BaseAmount));
        Assert.Equal(source.Lines.Select(line => -line.NetAmount), mirror.Lines.Select(line => line.NetAmount));
        Assert.Equal(-source.LineTotalAmount, mirror.LineTotalAmount);
        Assert.Equal(source.VatCategories.Select(c => -c.TaxBasisAmount), mirror.VatCategories.Select(c => c.TaxBasisAmount));
        Assert.Equal(source.VatCategories.Select(c => -c.CalculatedVat), mirror.VatCategories.Select(c => c.CalculatedVat));
        Assert.Equal(-source.TaxBasisTotalAmount, mirror.TaxBasisTotalAmount);
        Assert.Equal(-source.TaxTotalAmount, mirror.TaxTotalAmount);
        Assert.Equal(-source.GrandTotalAmount, mirror.GrandTotalAmount);
        Assert.Equal(-source.DuePayableAmount, mirror.DuePayableAmount);

        // --- concrete source values -----------------------------------------------------------
        Assert.Equal(520.00m, source.LineTotalAmount); // 200 + 200 + 120
        Assert.Equal(400.00m, source.VatCategories[0].TaxBasisAmount); // 400 + 20 - 20
        Assert.Equal(76.00m, source.VatCategories[0].CalculatedVat);
        Assert.Equal(102.00m, source.VatCategories[1].TaxBasisAmount); // 120 - 12 - 6
        Assert.Equal(7.14m, source.VatCategories[1].CalculatedVat);
        Assert.Equal(38.00m, source.AllowanceTotalAmount); // absolute 12 + percent parts 26
        Assert.Equal(20.00m, source.ChargeTotalAmount);
        Assert.Equal(502.00m, source.TaxBasisTotalAmount);
        Assert.Equal(83.14m, source.TaxTotalAmount);
        Assert.Equal(585.14m, source.GrandTotalAmount);
        Assert.Equal(535.14m, source.DuePayableAmount); // 585.14 - PP 50

        // --- concrete mirror values -----------------------------------------------------------
        Assert.Equal([-200.00m, -200.00m, -120.00m], mirror.Lines.Select(line => line.NetAmount));
        Assert.Equal(-520.00m, mirror.LineTotalAmount);
        Assert.Equal(-400.00m, mirror.VatCategories[0].TaxBasisAmount); // -400 - 20 + 20
        Assert.Equal(-76.00m, mirror.VatCategories[0].CalculatedVat);
        Assert.Equal(-102.00m, mirror.VatCategories[1].TaxBasisAmount); // -120 + 12 + 6
        Assert.Equal(-7.14m, mirror.VatCategories[1].CalculatedVat);
        Assert.Equal(-502.00m, mirror.TaxBasisTotalAmount);
        Assert.Equal(-83.14m, mirror.TaxTotalAmount);
        Assert.Equal(-585.14m, mirror.GrandTotalAmount);
        Assert.Equal(-535.14m, mirror.DuePayableAmount); // -585.14 - PP (-50)

        // Allowance/Charge totals do NOT negate as wholes: each adjustment swaps kind in the
        // mirror (the reversed charge becomes an allowance and vice versa), so the header sums
        // follow the per-adjustment swap: allowance -6 = -(-20) - 26, charge +12. The tax bases
        // — what the VAT is computed from — still negate exactly (see above).
        Assert.Equal(-6.00m, mirror.AllowanceTotalAmount);
        Assert.Equal(12.00m, mirror.ChargeTotalAmount);

        // --- line-level adjustment conventions --------------------------------------------------
        // L2: the flipped allowance (+20 stored) is now a charge; the emitted ActualAmount keeps
        // the doc sign (docSign +1 for both invoice and correction), the contribution negates.
        var sourceL2Adj = Assert.Single(source.Lines[1].Adjustments);
        Assert.False(sourceL2Adj.IsCharge);
        Assert.Equal(20.00m, sourceL2Adj.ActualAmount);
        Assert.Equal(-20.00m, sourceL2Adj.ContributionToTaxBasis);

        var mirrorL2Adj = Assert.Single(mirror.Lines[1].Adjustments);
        Assert.True(mirrorL2Adj.IsCharge);
        Assert.Equal(20.00m, mirrorL2Adj.ActualAmount);
        Assert.Equal(20.00m, mirrorL2Adj.ContributionToTaxBasis); // net -220 + 20 = -200

        // L3: the percent is carried over unchanged; on the flipped base the computed value and
        // the contribution negate while the emitted |V| * docSign stays positive.
        var sourceL3Adj = Assert.Single(source.Lines[2].Adjustments);
        Assert.True(sourceL3Adj.IsCharge);
        Assert.Equal(20.00m, sourceL3Adj.ActualAmount);
        Assert.Equal(20.00m, sourceL3Adj.ContributionToTaxBasis);

        var mirrorL3Adj = Assert.Single(mirror.Lines[2].Adjustments);
        Assert.Equal(20m, mirrorL3Adj.Percent); // unchanged — the pin for the D2 correction
        Assert.True(mirrorL3Adj.IsCharge);
        Assert.Equal(20.00m, mirrorL3Adj.ActualAmount);  // Round2(-100 * 20 / 100) = -20 -> |-20| * docSign(+1)
        Assert.Equal(-20.00m, mirrorL3Adj.ContributionToTaxBasis); // net -100 - 20 = -120

        // --- document-level allocations: kind swap for the absolutes, unchanged percent ---------
        var sourceCharge = source.DocumentAdjustments[0];
        Assert.True(sourceCharge.IsCharge);
        Assert.Equal(20.00m, sourceCharge.TotalActualAmount);
        Assert.Equal(400.00m, Assert.Single(sourceCharge.Categories).BasisAmount);
        Assert.Equal(20.00m, Assert.Single(sourceCharge.Categories).ActualAmount);

        var sourceAllowance = source.DocumentAdjustments[1];
        Assert.False(sourceAllowance.IsCharge);
        Assert.Equal(12.00m, sourceAllowance.TotalActualAmount);
        Assert.Equal(120.00m, Assert.Single(sourceAllowance.Categories).BasisAmount);
        Assert.Equal(12.00m, Assert.Single(sourceAllowance.Categories).ActualAmount);

        var sourcePercent = source.DocumentAdjustments[2];
        Assert.False(sourcePercent.IsCharge);
        Assert.Equal(26.00m, sourcePercent.TotalActualAmount); // parts -20.00 and -6.00, emitted as magnitudes
        Assert.Equal(20.00m, sourcePercent.Categories[0].ActualAmount);
        Assert.Equal(6.00m, sourcePercent.Categories[1].ActualAmount);

        // Mirror: the reversed charge is stored -20 -> allowance kind; the reversed allowance is
        // stored +12 -> charge kind; the percent adjustment is untouched (indicator and emitted
        // parts unchanged, only their bases negate).
        var mirrorCharge = mirror.DocumentAdjustments[0];
        Assert.False(mirrorCharge.IsCharge); // kind swap: was the source's charge
        Assert.Equal(20.00m, mirrorCharge.TotalActualAmount);
        Assert.Equal(-400.00m, Assert.Single(mirrorCharge.Categories).BasisAmount);
        Assert.Equal(20.00m, Assert.Single(mirrorCharge.Categories).ActualAmount);

        var mirrorAllowance = mirror.DocumentAdjustments[1];
        Assert.True(mirrorAllowance.IsCharge); // kind swap: was the source's allowance
        Assert.Equal(12.00m, mirrorAllowance.TotalActualAmount);
        Assert.Equal(-120.00m, Assert.Single(mirrorAllowance.Categories).BasisAmount);
        Assert.Equal(12.00m, Assert.Single(mirrorAllowance.Categories).ActualAmount);

        var mirrorPercent = mirror.DocumentAdjustments[2];
        Assert.False(mirrorPercent.IsCharge);
        Assert.Equal(26.00m, mirrorPercent.TotalActualAmount);
        Assert.Equal(-400.00m, mirrorPercent.Categories[0].BasisAmount);
        Assert.Equal(20.00m, mirrorPercent.Categories[0].ActualAmount);
        Assert.Equal(-120.00m, mirrorPercent.Categories[1].BasisAmount);
        Assert.Equal(6.00m, mirrorPercent.Categories[1].ActualAmount);
    }
}
