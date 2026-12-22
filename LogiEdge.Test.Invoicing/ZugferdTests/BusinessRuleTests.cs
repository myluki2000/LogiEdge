using System.Globalization;
using System.Xml.Linq;
using LogiEdge.Service.Invoicing.Calculation;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>
/// Business-rule self-checks: re-derive the EN16931/CII identities from the generated XML alone
/// (line totals, BR-CO-12/13 tax-basis identity, BR-CO-14 tax total, grand total, due payable).
/// </summary>
public class BusinessRuleTests
{

    public static IEnumerable<object[]> All => ZugferdFixtures.All;

    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    [Theory]
    [MemberData(nameof(All))]
    public void Line_Totals_Match_Quantity_Price_And_Adjustments(ZugferdFixtures.Fixture fixture)
    {
        (_, XDocument document) = ZugferdFixtures.Render(fixture);

        foreach (XElement line in document.Descendants(Rsm + "SupplyChainTradeTransaction").Descendants(Ram + "IncludedSupplyChainTradeLineItem"))
        {
            decimal quantity = Parse(line, Ram + "SpecifiedLineTradeDelivery", Ram + "BilledQuantity");
            decimal price = Parse(line, Ram + "SpecifiedLineTradeAgreement", Ram + "NetPriceProductTradePrice", Ram + "ChargeAmount");

            decimal expected = MoneyMath.Round2(quantity * price);

            decimal baseAmount = MoneyMath.Round2(quantity * price);

            foreach (XElement adjustment in line.Descendants(Ram + "SpecifiedTradeAllowanceCharge"))
            {
                bool isCharge = adjustment.Element(Ram + "ChargeIndicator")!.Element(Udt + "Indicator")!.Value == "true";

                // Percent adjustments apply to the line base (qty × price), not the running total.
                decimal contribution = adjustment.Element(Ram + "CalculationPercent") is { } percent
                    ? MoneyMath.Round2(baseAmount * Parse(percent) / 100m)
                    : Parse(adjustment, Ram + "ActualAmount");

                expected += isCharge ? contribution : -contribution;
            }

            decimal actualLineTotal = Parse(line, Ram + "SpecifiedLineTradeSettlement", Ram + "SpecifiedTradeSettlementLineMonetarySummation", Ram + "LineTotalAmount");
            if (expected != actualLineTotal)
                Assert.Fail($"line {Parse(line, Ram + "AssociatedDocumentLineDocument", Ram + "LineID")}: expected line total {expected}, actual {actualLineTotal}");
        }
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Header_Totals_Satisfy_En16931_Identities(ZugferdFixtures.Fixture fixture)
    {
        (_, XDocument document) = ZugferdFixtures.Render(fixture);

        XElement settlement = document.Descendants(Ram + "ApplicableHeaderTradeSettlement").Single();
        XElement summation = settlement.Element(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation")!;

        decimal lineTotal = Parse(summation, Ram + "LineTotalAmount");
        decimal chargeTotal = OptionalParse(summation, Ram + "ChargeTotalAmount");
        decimal allowanceTotal = OptionalParse(summation, Ram + "AllowanceTotalAmount");
        decimal taxBasis = Parse(summation, Ram + "TaxBasisTotalAmount");
        decimal taxTotal = Parse(summation, Ram + "TaxTotalAmount");
        decimal grandTotal = Parse(summation, Ram + "GrandTotalAmount");
        decimal prepaid = OptionalParse(summation, Ram + "TotalPrepaidAmount");
        decimal duePayable = Parse(summation, Ram + "DuePayableAmount");

        // BR-CO-12/13: TaxBasisTotal == LineTotal − AllowanceTotal + ChargeTotal.
        Assert.Equal(lineTotal - allowanceTotal + chargeTotal, taxBasis);

        // BR-CO-14: TaxTotalAmount == Σ header ApplicableTradeTax/CalculatedAmount.
        decimal calculatedVat = settlement.Elements(Ram + "ApplicableTradeTax").Sum(tax => Parse(tax, Ram + "CalculatedAmount"));
        Assert.Equal(calculatedVat, taxTotal);

        // GrandTotal == TaxBasis + TaxTotal; DuePayable == GrandTotal − TotalPrepaid.
        Assert.Equal(taxBasis + taxTotal, grandTotal);
        Assert.Equal(grandTotal - prepaid, duePayable);

        // The header line total must equal the sum of the line-level totals.
        decimal linesSum = document.Descendants(Ram + "SpecifiedTradeSettlementLineMonetarySummation")
            .Sum(line => Parse(line, Ram + "LineTotalAmount"));
        Assert.Equal(linesSum, lineTotal);
    }

    // ------------------------------------------------------------------ helpers

    private static decimal Parse(XElement element, params XName[] path)
    {
        XElement? node = element;
        foreach (XName name in path)
        {
            node = node?.Element(name);
            if (node is null)
                Assert.Fail($"missing <{name.LocalName}> under <{element.Name.LocalName}>");
        }

        return decimal.Parse(node!.Value, CultureInfo.InvariantCulture);
    }

    private static decimal OptionalParse(XElement element, XName name)
    {
        XElement? node = element.Element(name);
        return node is null ? 0m : decimal.Parse(node.Value, CultureInfo.InvariantCulture);
    }
}
