using System.Text;
using System.Xml.Linq;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Zugferd;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>Fixture table shared by the golden-file, XSD and business-rule tests.</summary>
public static class ZugferdFixtures
{
    public sealed record Fixture(string Name, string GoldenFile, Func<Invoice> Build);

    public static IEnumerable<object[]> All { get; } = new[]
    {
        new Fixture("simple invoice (380)", "golden_invoice_simple.xml", ZugferdTestHelper.SimpleInvoice),
        new Fixture("multi-rate invoice with adjustments (380)", "golden_invoice_adjustments.xml", ZugferdTestHelper.MultiRateAdjustmentsInvoice),
        new Fixture("credit note (381)", "golden_credit_note.xml", ZugferdTestHelper.CreditNoteFixture),
        new Fixture("correction storno (384)", "golden_correction_storno.xml", ZugferdTestHelper.CorrectionStorno),
        new Fixture("correction addition (384)", "golden_correction_addition.xml", ZugferdTestHelper.CorrectionAddition),
        new Fixture("invoice with payment target and due date (380)", "golden_invoice_due_date.xml", ZugferdTestHelper.InvoiceWithDueDate),
    }.Select(fixture => new object[] { fixture });

    /// <summary>Builds the entity, runs the engine and renders the XML in one step.</summary>
    public static (byte[] Xml, XDocument Document) Render(Fixture fixture)
    {
        (Invoice invoice, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(fixture.Build());
        byte[] xml = ZugferdXmlWriter.Write(invoice, calculation);
        return (xml, XDocument.Load(new MemoryStream(xml)));
    }
}

public class GoldenFileTests
{

    public static IEnumerable<object[]> All => ZugferdFixtures.All;

    [Theory]
    [MemberData(nameof(All))]
    public void Generated_Matches_Golden_ElementByElement(ZugferdFixtures.Fixture fixture)
    {
        (_, XDocument actual) = ZugferdFixtures.Render(fixture);
        XDocument golden = ZugferdResources.LoadGolden(fixture.GoldenFile);

        XmlStructureComparer.AssertSameDocument(golden, actual);
    }

    [Fact]
    public void Root_Declares_Exact_Namespace_Block()
    {
        var fixture = new ZugferdFixtures.Fixture("simple", "golden_invoice_simple.xml", ZugferdTestHelper.SimpleInvoice);
        (_, XDocument document) = ZugferdFixtures.Render(fixture);

        var expected = new (string Prefix, string Uri)[]
        {
            ("rsm", "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"),
            ("qdt", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100"),
            ("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"),
            ("xs", "http://www.w3.org/2001/XMLSchema"),
            ("udt", "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"),
        };

        var actual = document.Root!
            .Attributes()
            .Where(attribute => attribute.Name.NamespaceName == XNamespace.Xmlns.NamespaceName)
            .Select(attribute => (attribute.Name.LocalName, attribute.Value))
            .ToArray();

        Assert.Equal(expected, actual);
    }
}

public class FormattingTests
{

    public static IEnumerable<object[]> All => ZugferdFixtures.All;

    [Theory]
    [MemberData(nameof(All))]
    public void Declaration_Is_Single_Quotes_Utf8_No_Bom(ZugferdFixtures.Fixture fixture)
    {
        (byte[] xml, _) = ZugferdFixtures.Render(fixture);

        Assert.False(xml.Length > 3 && xml[0] == 0xEF && xml[1] == 0xBB && xml[2] == 0xBF, "output must not start with a UTF-8 BOM");

        string firstLine = Encoding.UTF8.GetString(xml).Split('\n')[0];
        Assert.Equal("<?xml version='1.0' encoding='UTF-8'?>", firstLine);
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Never_Emits_Negative_Zero(ZugferdFixtures.Fixture fixture)
    {
        (byte[] xml, _) = ZugferdFixtures.Render(fixture);
        string text = Encoding.UTF8.GetString(xml);

        Assert.DoesNotContain("-0.00", text);
        Assert.DoesNotContain("-0.0000", text);
    }

    // Audit L9: the negative-zero guard must fire AFTER rounding — sub-cent negatives like -0.001
    // at 2 decimals format to "-0.00" without it.
    [Fact]
    public void Format_Normalizes_SubCent_Negatives_To_Positive_Zero()
    {
        Assert.Equal("0.00", ZugferdXmlWriter.Format(-0.001m, 2));
        Assert.Equal("0.00", ZugferdXmlWriter.Format(-0.004m, 2));
        Assert.Equal("0.0000", ZugferdXmlWriter.Format(-0.00001m, 4));
        Assert.Equal("0.00", ZugferdXmlWriter.Format(0m, 2));
        Assert.Equal("-0.01", ZugferdXmlWriter.Format(-0.005m, 2)); // tie: half away from zero
        Assert.Equal("0.01", ZugferdXmlWriter.Format(0.005m, 2));
    }

    [Fact]
    public void Format_Keeps_Precision_Digits_And_Sign()
    {
        Assert.Equal("-1.50", ZugferdXmlWriter.Format(-1.5m, 2));
        Assert.Equal("1.0050", ZugferdXmlWriter.Format(1.005m, 4));
        Assert.Equal("-0.0001", ZugferdXmlWriter.Format(-0.0001m, 4));
        Assert.Equal("1234.56", ZugferdXmlWriter.Format(1234.56m, 2));
    }
}
