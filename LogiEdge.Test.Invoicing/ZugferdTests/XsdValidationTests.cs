using System.Xml;
using System.Xml.Schema;
using LogiEdge.Service.Invoicing.Zugferd;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>
/// Validates every generated document against the Factur-X 1.09.2 EXTENDED profile XSD
/// (the strict CII D22B subset) — zero validation errors required.
/// </summary>
public class XsdValidationTests
{
    public static IEnumerable<object[]> All => ZugferdFixtures.All;

    // The profile schema plus its 3 imports. .NET 10's XmlSchemaSet does not resolve relative
    // xs:import schemaLocation references when adding a single file, so all four files are
    // added explicitly in dependency order.
    private static readonly string[] SchemaFiles =
    {
        "Xsd/Factur-X_1.09.2_EXTENDED_urn_un_unece_uncefact_data_standard_QualifiedDataType_100.xsd",
        "Xsd/Factur-X_1.09.2_EXTENDED_urn_un_unece_uncefact_data_standard_ReusableAggregateBusinessInformationEntity_100.xsd",
        "Xsd/Factur-X_1.09.2_EXTENDED_urn_un_unece_uncefact_data_standard_UnqualifiedDataType_100.xsd",
        "Xsd/Factur-X_1.09.2_EXTENDED.xsd",
    };

    [Theory]
    [MemberData(nameof(All))]
    public void Generated_Validates_Against_Profile_Xsd(ZugferdFixtures.Fixture fixture)
    {
        (byte[] xml, _) = ZugferdFixtures.Render(fixture);

        List<string> errors = Validate(xml);
        if (errors.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine, errors));
    }

    internal static List<string> Validate(byte[] xml)
    {
        var schemas = new XmlSchemaSet();
        foreach (string file in SchemaFiles)
            schemas.Add(null, ZugferdResources.Path(file));

        // .NET 10: ValidationType.Schema replaces the legacy XmlValidationFlags.SchemaValidation.
        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
        };
        settings.Schemas.Add(schemas);

        var errors = new List<string>();
        settings.ValidationEventHandler += (object sender, ValidationEventArgs eventArgs) => errors.Add(eventArgs.Exception.Message);

        using var reader = XmlReader.Create(new MemoryStream(xml), settings);
        while (reader.Read())
        {
        }

        return errors;
    }
}
