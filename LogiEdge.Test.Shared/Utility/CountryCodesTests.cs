using System.Globalization;
using LogiEdge.Shared.Utility;

namespace LogiEdge.Test.Shared.Utility
{
    public class CountryCodesTests
    {
        /// <summary>Every alias string from the legacy pipe-separated NamesByCode values (pre-localization rework).</summary>
        private static readonly (string Alias, string ExpectedCode)[] LegacyAliases =
        {
            ("Deutschland", "DE"),
            ("Germany", "DE"),
            ("Deutschland (De)", "DE"),
            ("Österreich", "AT"),
            ("Austria", "AT"),
            ("Oesterreich", "AT"),
            ("Schweiz", "CH"),
            ("Switzerland", "CH"),
            ("Suisse", "CH"),
            ("Svizzera", "CH"),
            ("Niederlande", "NL"),
            ("Netherlands", "NL"),
            ("Holland", "NL"),
            ("Belgien", "BE"),
            ("Belgium", "BE"),
            ("Bélgique", "BE"),
            ("Frankreich", "FR"),
            ("France", "FR"),
            ("França", "FR"),
            ("Luxemburg", "LU"),
            ("Luxembourg", "LU"),
            ("Italien", "IT"),
            ("Italy", "IT"),
            ("Italia", "IT"),
            ("Spanien", "ES"),
            ("Spain", "ES"),
            ("España", "ES"),
            ("Polen", "PL"),
            ("Poland", "PL"),
            ("Tschechien", "CZ"),
            ("Czechia", "CZ"),
            ("Česko", "CZ"),
            ("Czech Republic", "CZ"),
            ("Slowakei", "SK"),
            ("Slovakia", "SK"),
            ("Ungarn", "HU"),
            ("Hungary", "HU"),
            ("Rumänien", "RO"),
            ("Romania", "RO"),
            ("Bulgarien", "BG"),
            ("Bulgaria", "BG"),
            ("Slowenien", "SI"),
            ("Slovenia", "SI"),
            ("Kroatien", "HR"),
            ("Croatia", "HR"),
            ("Serbien", "RS"),
            ("Serbia", "RS"),
            ("Bosnien und Herzegowina", "BA"),
            ("Bosnia and Herzegovina", "BA"),
            ("Montenegro", "ME"),
            ("Nordmazedonien", "MK"),
            ("North Macedonia", "MK"),
            ("Macedonia", "MK"),
            ("Albanien", "AL"),
            ("Albania", "AL"),
            ("Griechenland", "GR"),
            ("Greece", "GR"),
            ("Ελλάδα", "GR"),
            ("Portugal", "PT"),
            ("Dänemark", "DK"),
            ("Denmark", "DK"),
            ("Schweden", "SE"),
            ("Sweden", "SE"),
            ("Norwegen", "NO"),
            ("Norway", "NO"),
            ("Finnland", "FI"),
            ("Finland", "FI"),
            ("Island", "IS"),
            ("Iceland", "IS"),
            ("Liechtenstein", "LI"),
            ("Irland", "IE"),
            ("Ireland", "IE"),
            ("Großbritannien", "GB"),
            ("Great Britain", "GB"),
            ("United Kingdom", "GB"),
            ("UK", "GB"),
            ("England", "GB"),
            ("Ausland", "XX"),
            ("Foreign country", "XX"),
            ("International", "XX"),
            ("Internationale Lieferung", "XX"),
        };

        public static IEnumerable<object[]> LegacyAliasData() =>
            LegacyAliases.Select(alias => new object[] { alias.Alias, alias.ExpectedCode });

        [Theory]
        [MemberData(nameof(LegacyAliasData))]
        public void Resolve_ResolvesEveryLegacyAlias_ToItsCode(string alias, string expectedCode)
            => Assert.Equal(expectedCode, CountryCodes.Resolve(alias));

        [Fact]
        public void DisplayName_ReturnsGermanName_ForGermanCultures()
        {
            Assert.Equal("Deutschland", CountryCodes.DisplayName("DE", new CultureInfo("de-DE")));
            Assert.Equal("Deutschland", CountryCodes.DisplayName("DE", new CultureInfo("de")));
            Assert.Equal("Ausland", CountryCodes.DisplayName("XX", new CultureInfo("de-DE")));
        }

        [Fact]
        public void DisplayName_ReturnsEnglishName_ForEnglishOrMissingCulture()
        {
            Assert.Equal("Germany", CountryCodes.DisplayName("DE", new CultureInfo("en")));
            Assert.Equal("Germany", CountryCodes.DisplayName("DE"));
        }

        [Fact]
        public void DisplayName_FallsBackToEnglish_ForCultureWithoutLocalizedNames()
            => Assert.Equal("Germany", CountryCodes.DisplayName("DE", new CultureInfo("fr")));

        [Fact]
        public void DisplayName_ReturnsNull_ForUnknownCode()
        {
            Assert.Null(CountryCodes.DisplayName("ZZ"));
            Assert.Null(CountryCodes.DisplayName("ZZ", new CultureInfo("de-DE")));
        }

        [Fact]
        public void Countries_HasNonEmptyEnglishName_AndIsoCodeMatchesKey()
        {
            Assert.NotEmpty(CountryCodes.Countries);
            foreach ((string code, Country country) in CountryCodes.Countries)
            {
                Assert.False(string.IsNullOrWhiteSpace(country.EnglishName), $"EnglishName is empty for {code}");
                Assert.Equal(code, country.IsoCode);
            }
        }
    }
}
