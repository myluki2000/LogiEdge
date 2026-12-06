using System.Globalization;
using LogiEdge.Shared.Utility;

namespace LogiEdge.Test.Shared.Utility
{
    public class PaymentMeansTests
    {
        [Fact]
        public void All_ContainsExactlyTheSupportedCodes() =>
            Assert.Equal(["10", "30", "48", "58", "59"], PaymentMeans.All.Select(o => o.Code).ToArray());

        [Theory]
        [InlineData("10", "Cash payment")]
        [InlineData("30", "Credit transfer")]
        [InlineData("48", "Bank card")]
        [InlineData("58", "SEPA credit transfer")]
        [InlineData("59", "SEPA direct debit")]
        [InlineData(" 58 ", "SEPA credit transfer")]
        public void FindByCode_ResolvesKnownCodes(string code, string expectedName)
        {
            PaymentMeans.Option? option = PaymentMeans.FindByCode(code);
            Assert.NotNull(option);
            Assert.Equal(expectedName, option!.Name);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("XYZ")]
        [InlineData("580")]
        [InlineData("31")]
        [InlineData("49")]
        public void FindByCode_ReturnsNullForUnknownCodes(string? code) =>
            Assert.Null(PaymentMeans.FindByCode(code));

        [Fact]
        public void All_CodesAreUniqueAndFitTheThreeCharColumn()
        {
            string[] codes = PaymentMeans.All.Select(o => o.Code).ToArray();
            Assert.Equal(codes.Length, codes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(codes, code => Assert.True(code.Length <= 3, $"code '{code}' exceeds the 3-char column"));
        }

        [Fact]
        public void All_EveryOptionHasAGermanTranslation() =>
            Assert.All(PaymentMeans.All, option =>
                Assert.True(option.LocalizedNames.ContainsKey("de"), $"payment means {option.Code} has no German name"));

        [Theory]
        [InlineData("58", "SEPA credit transfer")]
        [InlineData("10", "Cash payment")]
        [InlineData("XYZ", "XYZ")]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void DisplayName_ResolvesKnownCodesAndFallsBackToRawCode(string? code, string? expected) =>
            Assert.Equal(expected, PaymentMeans.DisplayName(code));

        [Theory]
        [InlineData("10", null, "Cash payment")]
        [InlineData("10", "de", "Barzahlung")]
        [InlineData("30", "de", "Überweisung")]
        [InlineData("48", "de-DE", "Kartenzahlung")]
        [InlineData("58", "de-DE", "SEPA-Überweisung")]
        [InlineData("59", "de", "SEPA-Lastschrift")]
        [InlineData("10", "en", "Cash payment")]
        [InlineData("48", "fr", "Bank card")]
        public void DisplayName_LocalizesForTheGivenCulture(string code, string? cultureName, string expected) =>
            Assert.Equal(expected, PaymentMeans.DisplayName(code, cultureName is null ? null : new CultureInfo(cultureName)));

        [Fact]
        public void Option_LabelShowsNameAndCode() =>
            Assert.Equal("SEPA credit transfer (58)", PaymentMeans.All.Single(o => o.Code == "58").Label);

        [Fact]
        public void Option_LabelForCultureUsesTheLocalizedName()
        {
            PaymentMeans.Option option = PaymentMeans.All.Single(o => o.Code == "58");
            Assert.Equal("SEPA credit transfer (58)", option.LabelForCulture(null));
            Assert.Equal("SEPA-Überweisung (58)", option.LabelForCulture(new CultureInfo("de-DE")));
        }
    }
}
