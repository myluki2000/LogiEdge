using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Service.Invoicing.Calculation;

/// <summary>
/// Pure invoice calculation engine implementing the sign convention documented in Contracts.cs:
/// all result amounts are signed (positive for invoices, negative for credit notes), inputs carry
/// signed adjustment values (positive = charge, negative = allowance) which the engine combines
/// with the document sign. All rounding goes through <see cref="MoneyMath.Round2"/>
/// (2 decimals, half away from zero).
/// </summary>
/// <remarks>
/// AllowanceTotalAmount/ChargeTotalAmount are the DOCUMENT-level totals (the CII header elements,
/// see BR-CO-12 in the bundled Factur-X schematron). Line-level adjustments are already reflected
/// in the line nets and therefore in LineTotalAmount; counting them again would break the identity
/// TaxBasisTotalAmount == LineTotalAmount - AllowanceTotalAmount + ChargeTotalAmount (BR-CO-13)
/// and the consistency with the per-category tax bases.
/// </remarks>
public static class InvoiceCalculator
{
    public static InvoiceCalculationResult Calculate(InvoiceCalculationInput input)
    {
        Validate(input);

        decimal docSign = input.Kind == InvoiceKind.CreditNote ? -1m : 1m;

        // ---------------------------------------------------------------- lines
        var lineResults = new List<LineCalculationResult>(input.Lines.Count);
        decimal lineTotalAmount = 0m;

        for (int i = 0; i < input.Lines.Count; i++)
        {
            LineCalculationInput line = input.Lines[i];
            decimal baseAmount = MoneyMath.Round2(line.Quantity * line.NetUnitPrice);
            decimal netAmount = baseAmount;
            var adjustmentResults = new List<AdjustmentResult>(line.Adjustments.Count);

            foreach (AdjustmentCalculationInput adjustment in line.Adjustments)
            {
                // Percent: computed against the (signed) line base, so the value already carries
                // adjustment kind and document sign. Absolute: the stored sign carries the kind;
                // docSign aligns it with the document. Emitted CII ActualAmount = |value| * docSign.
                decimal computedValue = adjustment.Percent is null
                    ? adjustment.Amount!.Value
                    : MoneyMath.Round2(baseAmount * adjustment.Percent.Value / 100m);
                decimal actualAmount = Math.Abs(computedValue) * docSign;
                decimal contribution = adjustment.Percent is null ? computedValue * docSign : computedValue;

                netAmount += contribution;
                adjustmentResults.Add(new AdjustmentResult(
                    adjustment.Amount,
                    adjustment.Percent,
                    adjustment.Reason,
                    actualAmount,
                    contribution));
            }

            lineTotalAmount += netAmount;
            lineResults.Add(new LineCalculationResult(line.Position, baseAmount, netAmount, adjustmentResults));
        }

        // --------------------------------------------- VAT categories (first-seen order)
        var categoryOrder = new List<(VatCategory Category, decimal Rate)>();
        var categoryLineNets = new Dictionary<(VatCategory, decimal), decimal>();

        for (int i = 0; i < input.Lines.Count; i++)
        {
            LineCalculationInput line = input.Lines[i];
            var key = (line.VatCategory, line.VatRate);
            if (!categoryLineNets.ContainsKey(key))
                categoryOrder.Add(key);
            categoryLineNets[key] = categoryLineNets.GetValueOrDefault(key) + lineResults[i].NetAmount;
        }

        // ------------------------------------------------- document-level adjustments
        var categoryContributions = new Dictionary<(VatCategory, decimal), decimal>();
        var docAllocations = new List<DocumentAdjustmentAllocation>(input.DocumentAdjustments.Count);
        decimal allowanceTotalAmount = 0m;
        decimal chargeTotalAmount = 0m;

        foreach (AdjustmentCalculationInput adjustment in input.DocumentAdjustments)
        {
            var parts = new List<DocumentAdjustmentCategoryPart>();
            decimal totalActualAmount;
            decimal contributionSum;
            bool isCharge = adjustment.IsCharge;

            if (adjustment.Percent is not null)
            {
                // Percent: allocated across all VAT categories, each part rounded independently
                // (no remainder correction). Each part's computed value is signed by the category
                // basis and the stored percent and is that category's contribution; the emitted
                // CII value is |value| * docSign.
                totalActualAmount = 0m;
                contributionSum = 0m;
                foreach (var key in categoryOrder)
                {
                    decimal partBasis = categoryLineNets[key];
                    decimal partValue = MoneyMath.Round2(partBasis * adjustment.Percent.Value / 100m);
                    decimal partActual = Math.Abs(partValue) * docSign;

                    AddContribution(categoryContributions, key, partValue);
                    contributionSum += partValue;
                    totalActualAmount += partActual;
                    parts.Add(new DocumentAdjustmentCategoryPart(key.Category, key.Rate, partBasis, partActual));
                }
            }
            else
            {
                // Absolute: attributed to the first VAT category whose rate equals VatRate
                // (validated to exist); its basis is that category's signed line-net sum.
                var target = categoryOrder.First(key => key.Rate == adjustment.VatRate!.Value);
                contributionSum = adjustment.Amount!.Value * docSign;
                totalActualAmount = Math.Abs(adjustment.Amount!.Value) * docSign;

                AddContribution(categoryContributions, target, contributionSum);
                parts.Add(new DocumentAdjustmentCategoryPart(target.Category, target.Rate, categoryLineNets[target], totalActualAmount));
            }

            if (isCharge)
                chargeTotalAmount += contributionSum;
            else
                allowanceTotalAmount -= contributionSum;

            docAllocations.Add(new DocumentAdjustmentAllocation(isCharge, adjustment.Reason, totalActualAmount, parts));
        }

        // ------------------------------------------------- per-category VAT
        var vatCategories = new List<VatCategoryResult>(categoryOrder.Count);
        decimal categoryTaxBasisSum = 0m;
        decimal taxTotalAmount = 0m;

        foreach (var key in categoryOrder)
        {
            decimal taxBasis = categoryLineNets[key] + categoryContributions.GetValueOrDefault(key);
            decimal calculatedVat = MoneyMath.Round2(taxBasis * key.Rate / 100m);

            categoryTaxBasisSum += taxBasis;
            taxTotalAmount += calculatedVat;
            vatCategories.Add(new VatCategoryResult(key.Category, key.Rate, taxBasis, calculatedVat));
        }

        // ------------------------------------------------- header totals
        decimal taxBasisTotalAmount = lineTotalAmount - allowanceTotalAmount + chargeTotalAmount;
        if (taxBasisTotalAmount != categoryTaxBasisSum)
            throw new InvoiceCalculationException(
                "Internal inconsistency: TaxBasisTotalAmount does not equal the sum of the VAT category tax bases.");

        decimal grandTotalAmount = taxBasisTotalAmount + taxTotalAmount;
        decimal duePayableAmount = grandTotalAmount - input.PrepaidAmount;

        return new InvoiceCalculationResult(
            lineResults,
            docAllocations,
            vatCategories,
            lineTotalAmount,
            allowanceTotalAmount,
            chargeTotalAmount,
            taxBasisTotalAmount,
            taxTotalAmount,
            grandTotalAmount,
            duePayableAmount);
    }

    private static void AddContribution(Dictionary<(VatCategory, decimal), decimal> contributions, (VatCategory, decimal) key, decimal amount)
        => contributions[key] = contributions.GetValueOrDefault(key) + amount;

    private static void Validate(InvoiceCalculationInput input)
    {
        if (input.Lines.Count == 0)
            throw new InvoiceCalculationException("An invoice must contain at least one line.");

        foreach (LineCalculationInput line in input.Lines)
        {
            // Emission-precision guard (audit M7): ZugferdXmlWriter.Format emits quantity/price with
            // 4 decimals and money/rates with 2, so higher-precision inputs would round on emission
            // and break the emitted BilledQuantity × ChargeAmount = LineTotalAmount identities.
            if (line.Quantity != Math.Round(line.Quantity, 4))
                throw new InvoiceCalculationException(
                    $"Line at position {line.Position}: quantity {line.Quantity} has more than 4 decimal places.");

            if (line.NetUnitPrice != Math.Round(line.NetUnitPrice, 4))
                throw new InvoiceCalculationException(
                    $"Line at position {line.Position}: net unit price {line.NetUnitPrice} has more than 4 decimal places.");

            if (line.VatRate != Math.Round(line.VatRate, 2))
                throw new InvoiceCalculationException(
                    $"Line at position {line.Position}: VAT rate {line.VatRate} has more than 2 decimal places.");

            decimal baseAmount = MoneyMath.Round2(line.Quantity * line.NetUnitPrice);

            // Invoice: strictly positive base; credit note: strictly negative base; correction: any
            // non-zero sign (pure additions are all-positive, mirrors of originals with negative
            // lines are positive — the spec has no sign rule for 384, only arithmetic consistency).
            if (input.Kind switch
                {
                    InvoiceKind.Invoice => baseAmount <= 0m,
                    InvoiceKind.CreditNote => baseAmount >= 0m,
                    _ => baseAmount == 0m, // Correction
                })
                throw new InvoiceCalculationException(
                    $"Line at position {line.Position}: base amount {baseAmount} has an inconsistent sign for kind '{input.Kind}' " +
                    "(invoice lines require a positive base, credit note lines a negative base, correction lines any non-zero base).");

            foreach (AdjustmentCalculationInput adjustment in line.Adjustments)
                ValidateAdjustment(adjustment, $"line at position {line.Position}");

            // VAT rates are percentages and must lie in [0, 100] (BR-CO-04 sanity bound).
            if (line.VatRate < 0m || line.VatRate > 100m)
                throw new InvoiceCalculationException(
                    $"Line at position {line.Position}: VAT rate {line.VatRate} is out of range; the rate must be between 0 and 100.");

            // Factur-X BR-E/AE/G/IC-09 and EN 16931 BR-CO-04: zero-rated categories must carry a
            // zero VAT rate, so the computed VAT amount is 0 regardless of adjustments (hard error, never silent).
            if (line.VatCategory.RequiresZeroRate() && line.VatRate != 0m)
                throw new InvoiceCalculationException(
                    $"Line at position {line.Position}: VAT category '{line.VatCategory.ToCode()}' requires VAT rate 0.");
        }

        var lineRates = new HashSet<decimal>(input.Lines.Select(line => line.VatRate));
        foreach (AdjustmentCalculationInput adjustment in input.DocumentAdjustments)
        {
            ValidateAdjustment(adjustment, "document level");

            if (adjustment.Amount is null)
                continue; // percent adjustments are allocated across all categories; no rate needed

            if (adjustment.VatRate is null)
                throw new InvoiceCalculationException(
                    $"Document-level absolute adjustment '{adjustment.Reason}' requires a VatRate.");

            if (!lineRates.Contains(adjustment.VatRate.Value))
                throw new InvoiceCalculationException(
                    $"Document-level absolute adjustment '{adjustment.Reason}': VAT rate {adjustment.VatRate} does not occur among the lines' rates.");
        }
    }

    private static void ValidateAdjustment(AdjustmentCalculationInput adjustment, string scope)
    {
        bool hasAmount = adjustment.Amount is not null;
        bool hasPercent = adjustment.Percent is not null;

        if (hasAmount == hasPercent)
            throw new InvoiceCalculationException(
                $"Adjustment '{adjustment.Reason}' ({scope}) must specify exactly one of Amount or Percent, but {(hasAmount ? "both" : "neither")} are set.");

        if (hasAmount && adjustment.Amount!.Value == 0m)
            throw new InvoiceCalculationException($"Adjustment '{adjustment.Reason}' ({scope}) has a zero amount. Enter a non-zero value (negative = allowance, positive = charge).");

        if (hasPercent && adjustment.Percent!.Value == 0m)
            throw new InvoiceCalculationException($"Adjustment '{adjustment.Reason}' ({scope}) has a zero percent. Enter a non-zero value (negative = allowance, positive = charge).");
    }
}
