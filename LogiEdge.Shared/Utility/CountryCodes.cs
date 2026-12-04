using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LogiEdge.Shared.Utility
{
    /// <summary>
    /// Single source of truth for country data (ISO 3166-1 alpha-2 codes, English names, localized display names)
    /// and free-text resolution. Customer addresses store the code; Resolve is still applied as a guard for dirty
    /// legacy data. The invoice form always allows a manual override. "XX" is the sentinel for foreign/unknown countries.
    /// DisplayName(code, culture) is the one localization seam: UIs default to English until app-level culture switching exists.
    /// </summary>
    public static class CountryCodes
    {
        private static readonly Dictionary<string, Country> ByCode = BuildCountries();

        /// <summary>Informal/other-language extra aliases per code (e.g. "Holland", "UK") that stay resolvable via Resolve.</summary>
        private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ExtraAliasesByCode = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["DE"] = ["Deutschland (De)"],
            ["AT"] = ["Oesterreich"],
            ["CH"] = ["Suisse", "Svizzera"],
            ["NL"] = ["Holland"],
            ["BE"] = ["Bélgique"],
            ["FR"] = ["França"],
            ["IT"] = ["Italia"],
            ["ES"] = ["España"],
            ["CZ"] = ["Česko", "Czech Republic"],
            ["MK"] = ["Macedonia"],
            ["GR"] = ["Ελλάδα"],
            ["GB"] = ["Great Britain", "UK", "England"],
            ["XX"] = ["International", "Internationale Lieferung"],
        };

        /// <summary>Alias → ISO code lookup: English names + localized names + extra aliases (case-insensitive).</summary>
        private static readonly Dictionary<string, string> Lookup = BuildLookup();

        /// <summary>All countries keyed by ISO alpha-2 code (case-insensitive); single source of truth for country data.</summary>
        public static IReadOnlyDictionary<string, Country> Countries { get; } = ByCode;

        /// <summary>ISO alpha-2 options with English names, for country dropdowns.</summary>
        public static IReadOnlyList<(string Code, string Name)> Options { get; } =
            ByCode.Select(kvp => (kvp.Key, kvp.Value.EnglishName)).ToList();

        /// <summary>Returns the ISO alpha-2 code for a free-text country name or alias, or null when unresolvable.</summary>
        public static string? Resolve(string? countryText)
        {
            if (string.IsNullOrWhiteSpace(countryText)) return null;
            string trimmed = countryText.Trim();

            // Already an ISO code?
            if (ByCode.ContainsKey(trimmed))
                return trimmed.ToUpperInvariant();

            return Lookup.TryGetValue(trimmed, out string? code) ? code : null;
        }

        /// <summary>
        /// Display name for an ISO alpha-2 code (case-insensitive); null/unknown → null.
        /// Culture match order: exact culture name (e.g. "de-DE"), then two-letter language ("de"), then English fallback.
        /// </summary>
        public static string? DisplayName(string? code, CultureInfo? culture = null)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            if (!ByCode.TryGetValue(code.Trim(), out Country? country)) return null;

            if (culture is not null)
            {
                if (TryGetLocalized(country, culture.Name, out string? name))
                    return name;
                if (TryGetLocalized(country, culture.TwoLetterISOLanguageName, out name))
                    return name;
            }
            return country.EnglishName;
        }

        /// <summary>ISO alpha-2 options with names localized to the given culture (exact culture → language → English fallback).</summary>
        public static IReadOnlyList<(string Code, string Name)> OptionsForCulture(CultureInfo? culture) =>
            ByCode.Select(kvp => (kvp.Key, DisplayName(kvp.Key, culture)!)).ToList();

        private static bool TryGetLocalized(Country country, string cultureName, out string name)
        {
            foreach ((string tag, string localizedName) in country.LocalizedNames)
            {
                if (tag.Equals(cultureName, StringComparison.OrdinalIgnoreCase))
                {
                    name = localizedName;
                    return true;
                }
            }

            name = null!;
            return false;
        }

        private static Dictionary<string, Country> BuildCountries() => new(StringComparer.OrdinalIgnoreCase)
        {
            ["DE"] = Create("DE", "Germany", "Deutschland"),
            ["AT"] = Create("AT", "Austria", "Österreich"),
            ["CH"] = Create("CH", "Switzerland", "Schweiz"),
            ["NL"] = Create("NL", "Netherlands", "Niederlande"),
            ["BE"] = Create("BE", "Belgium", "Belgien"),
            ["FR"] = Create("FR", "France", "Frankreich"),
            ["LU"] = Create("LU", "Luxembourg", "Luxemburg"),
            ["IT"] = Create("IT", "Italy", "Italien"),
            ["ES"] = Create("ES", "Spain", "Spanien"),
            ["PL"] = Create("PL", "Poland", "Polen"),
            ["CZ"] = Create("CZ", "Czechia", "Tschechien"),
            ["SK"] = Create("SK", "Slovakia", "Slowakei"),
            ["HU"] = Create("HU", "Hungary", "Ungarn"),
            ["RO"] = Create("RO", "Romania", "Rumänien"),
            ["BG"] = Create("BG", "Bulgaria", "Bulgarien"),
            ["SI"] = Create("SI", "Slovenia", "Slowenien"),
            ["HR"] = Create("HR", "Croatia", "Kroatien"),
            ["RS"] = Create("RS", "Serbia", "Serbien"),
            ["BA"] = Create("BA", "Bosnia and Herzegovina", "Bosnien und Herzegowina"),
            ["ME"] = Create("ME", "Montenegro"),
            ["MK"] = Create("MK", "North Macedonia", "Nordmazedonien"),
            ["AL"] = Create("AL", "Albania", "Albanien"),
            ["GR"] = Create("GR", "Greece", "Griechenland"),
            ["PT"] = Create("PT", "Portugal"),
            ["DK"] = Create("DK", "Denmark", "Dänemark"),
            ["SE"] = Create("SE", "Sweden", "Schweden"),
            ["NO"] = Create("NO", "Norway", "Norwegen"),
            ["FI"] = Create("FI", "Finland", "Finnland"),
            ["IS"] = Create("IS", "Iceland", "Island"),
            ["LI"] = Create("LI", "Liechtenstein"),
            ["IE"] = Create("IE", "Ireland", "Irland"),
            ["GB"] = Create("GB", "United Kingdom", "Großbritannien"),
            ["XX"] = Create("XX", "Foreign country", "Ausland"),
        };

        private static Country Create(string code, string englishName, string? germanName = null)
        {
            var localizedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (germanName is not null)
                localizedNames["de"] = germanName;

            return new Country
            {
                IsoCode = code,
                EnglishName = englishName,
                LocalizedNames = localizedNames,
            };
        }

        private static Dictionary<string, string> BuildLookup()
        {
            var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach ((string code, Country country) in ByCode)
            {
                AddAlias(lookup, country.EnglishName, code);
                foreach (string name in country.LocalizedNames.Values)
                    AddAlias(lookup, name, code);

                if (ExtraAliasesByCode.TryGetValue(code, out IReadOnlyList<string>? extraAliases))
                {
                    foreach (string name in extraAliases)
                        AddAlias(lookup, name, code);
                }
            }
            return lookup;
        }

        private static void AddAlias(Dictionary<string, string> lookup, string alias, string code) => lookup[alias] = code;
    }
}
