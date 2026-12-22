using System.Xml.Linq;

namespace LogiEdge.Test.Invoicing.ZugferdTests;

/// <summary>
/// Resolves the golden/XSD resources. The test project does not copy content to the output
/// directory (no csproj item entries), so the Resources folder is located by walking up from the
/// test assembly's base directory until a directory containing Resources/Zugferd is found.
/// </summary>
internal static class ZugferdResources
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = System.IO.Path.Combine(directory.FullName, "Resources", "Zugferd");
            if (Directory.Exists(candidate))
                return candidate;

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the Resources/Zugferd folder relative to the test output directory.");
    }

    public static string Path(string fileName) => System.IO.Path.Combine(Root, fileName);

    public static XDocument LoadGolden(string fileName)
    {
        string path = Path(fileName);
        if (!File.Exists(path))
            Assert.Fail($"Golden file not found: {path}");

        return XDocument.Load(path);
    }
}

/// <summary>
/// Compares two XML documents element by element (namespace URI, local name, attribute name/value,
/// leaf text, child order) so the comparison stays robust against indentation and prefix choice.
/// Namespace declarations (xmlns:*) are excluded from the attribute comparison; a dedicated test
/// pins the exact namespace block of the generated output.
/// </summary>
internal static class XmlStructureComparer
{
    public static void AssertSameDocument(XDocument expected, XDocument actual) =>
        AssertSameElement(expected.Root!, actual.Root!);

    private static void AssertSameElement(XElement expected, XElement actual)
    {
        Check(expected.Name.NamespaceName == actual.Name.NamespaceName,
            $"element namespace mismatch: expected <{expected.Name.LocalName}> in '{expected.Name.NamespaceName}', actual is in '{actual.Name.NamespaceName}'");
        Check(expected.Name.LocalName == actual.Name.LocalName,
            $"element name mismatch: expected <{expected.Name.LocalName}>, actual <{actual.Name.LocalName}>");

        CompareAttributes(expected, actual);

        var expectedChildren = expected.Elements().ToList();
        var actualChildren = actual.Elements().ToList();
        Check(expectedChildren.Count == actualChildren.Count,
            $"child count of <{expected.Name.LocalName}>: expected {expectedChildren.Count}, actual {actualChildren.Count}");

        for (int i = 0; i < expectedChildren.Count; i++)
            AssertSameElement(expectedChildren[i], actualChildren[i]);

        CompareText(expected, actual);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            Assert.Fail(message);
    }

    private static void CompareAttributes(XElement expected, XElement actual)
    {
        var expectedAttributes = expected.Attributes()
            .Where(attribute => attribute.Name.NamespaceName != XNamespace.Xmlns.NamespaceName)
            .ToList();
        var actualAttributes = actual.Attributes()
            .Where(attribute => attribute.Name.NamespaceName != XNamespace.Xmlns.NamespaceName)
            .ToList();

        Check(expectedAttributes.Count == actualAttributes.Count,
            $"attribute count of <{expected.Name.LocalName}>: expected {expectedAttributes.Count}, actual {actualAttributes.Count}");

        foreach (XAttribute expectedAttribute in expectedAttributes)
        {
            XAttribute? actualAttribute = actualAttributes.FirstOrDefault(attribute =>
                attribute.Name.LocalName == expectedAttribute.Name.LocalName &&
                attribute.Name.NamespaceName == expectedAttribute.Name.NamespaceName);

            Check(actualAttribute is not null, $"missing attribute '{expectedAttribute.Name.LocalName}' on <{expected.Name.LocalName}>");
            Check(expectedAttribute.Value == actualAttribute!.Value,
                $"attribute '{expectedAttribute.Name.LocalName}' of <{expected.Name.LocalName}>: expected '{expectedAttribute.Value}', actual '{actualAttribute.Value}'");
        }
    }

    private static void CompareText(XElement expected, XElement actual)
    {
        // Direct text nodes: whitespace-only padding (indentation in hand-written golden files) is
        // ignored; any meaningful text must match exactly. Container elements have no meaningful
        // direct text in CII documents, leaf elements carry their value verbatim.
        var expectedText = DirectText(expected);
        var actualText = DirectText(actual);

        Check(expectedText.SequenceEqual(actualText),
            $"text of <{expected.Name.LocalName}>: expected [{string.Join("][", expectedText)}], actual [{string.Join("][", actualText)}]");
    }

    private static List<string> DirectText(XElement element) =>
        element.Nodes()
            .OfType<XText>()
            .Where(text => !string.IsNullOrWhiteSpace(text.Value))
            .Select(text => text.Value.Trim())
            .ToList();
}
