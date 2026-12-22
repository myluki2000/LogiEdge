using System.Globalization;
using LogiEdge.Shared.Units;

namespace LogiEdge.Test.Shared.Units
{
    public class MeasureUnitsTests
    {
        [Fact]
        public void All_ContainsExactlyTheSupportedCodes() =>
            Assert.Equal(["KMT", "C62", "H87", "HUR", "DAY", "TNE", "MTQ", "TKM", "LM", "MTR", "MTK", "LH"], MeasureUnits.All.Select(o => o.Code).ToArray());

        [Theory]
        [InlineData("KMT", "Kilometers")]
        [InlineData("kmt", "Kilometers")]
        [InlineData(" C62 ", "Lump sum")]
        [InlineData("H87", "Pieces")]
        [InlineData("h87", "Pieces")]
        [InlineData("HUR", "Hours")]
        [InlineData("DAY", "Days")]
        [InlineData("TNE", "Metric tonnes")]
        [InlineData("MTQ", "Cubic meters")]
        [InlineData("TKM", "Tonne-kilometers")]
        [InlineData("lm", "Linear meters")]
        [InlineData("MTR", "Meters")]
        [InlineData("MTK", "Square meters")]
        [InlineData("LH", "Labour hours")]
        public void FindByCode_ResolvesKnownCodes(string code, string expectedName)
        {
            MeasureUnits.Option? option = MeasureUnits.FindByCode(code);
            Assert.NotNull(option);
            Assert.Equal(expectedName, option!.Name);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("XYZ")]
        [InlineData("H870")]
        [InlineData("KM")]
        public void FindByCode_ReturnsNullForUnknownCodes(string? code) =>
            Assert.Null(MeasureUnits.FindByCode(code));

        [Fact]
        public void All_CodesAreUniqueAndFitTheThreeCharColumn()
        {
            string[] codes = MeasureUnits.All.Select(o => o.Code).ToArray();
            Assert.Equal(codes.Length, codes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(codes, code => Assert.True(code.Length <= 3, $"code '{code}' exceeds the 3-char column"));
        }

        [Fact]
        public void All_EveryOptionHasAGermanTranslation() =>
            Assert.All(MeasureUnits.All, option =>
                Assert.True(option.LocalizedNames.ContainsKey("de"), $"unit {option.Code} has no German name"));

        [Theory]
        [InlineData("H87", "Pieces")]
        [InlineData("KMT", "Kilometers")]
        [InlineData("XYZ", "XYZ")]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void DisplayName_ResolvesKnownCodesAndFallsBackToRawCode(string? code, string? expected) =>
            Assert.Equal(expected, MeasureUnits.DisplayName(code));

        [Theory]
        [InlineData("H87", null, "Pieces")]
        [InlineData("H87", "de", "Stück")]
        [InlineData("H87", "de-DE", "Stück")]
        [InlineData("C62", null, "Lump sum")]
        [InlineData("C62", "de", "Pauschale")]
        [InlineData("KMT", "de-DE", "Kilometer")]
        [InlineData("TNE", "de", "Tonnen")]
        [InlineData("MTQ", "de", "Kubikmeter")]
        [InlineData("HUR", "en", "Hours")]
        [InlineData("DAY", "fr", "Days")]
        [InlineData("TKM", "de", "Tonnenkilometer")]
        [InlineData("LM", "de", "Laufende Meter")]
        [InlineData("MTK", "de-DE", "Quadratmeter")]
        [InlineData("LH", "de", "Mannstunden")]
        public void DisplayName_LocalizesForTheGivenCulture(string code, string? cultureName, string expected) =>
            Assert.Equal(expected, MeasureUnits.DisplayName(code, cultureName is null ? null : new CultureInfo(cultureName)));

        [Fact]
        public void Option_LabelShowsNameAndCode() =>
            Assert.Equal("Kilometers (KMT)", MeasureUnits.All.Single(o => o.Code == "KMT").Label);

        [Fact]
        public void Option_LabelForCultureUsesTheLocalizedName()
        {
            MeasureUnits.Option option = MeasureUnits.All.Single(o => o.Code == "C62");
            Assert.Equal("Lump sum (C62)", option.LabelForCulture(null));
            Assert.Equal("Pauschale (C62)", option.LabelForCulture(new CultureInfo("de-DE")));
        }
    }
}
