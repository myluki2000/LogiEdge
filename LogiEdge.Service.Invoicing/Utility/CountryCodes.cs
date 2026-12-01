namespace LogiEdge.Service.Invoicing.Utility;

/// <summary>
/// Resolves free-text country names (as stored on customer addresses) to ISO 3166-1 alpha-2 codes.
/// The invoice form always allows a manual override; this is only used for prefilling.
/// </summary>
public static class CountryCodes
{
    private static readonly Dictionary<string, string> NamesByCode = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DE"] = "Deutschland|Germany|Deutschland (De)",
        ["AT"] = "Österreich|Austria|Oesterreich",
        ["CH"] = "Schweiz|Switzerland|Suisse|Svizzera",
        ["NL"] = "Niederlande|Netherlands|Holland",
        ["BE"] = "Belgien|Belgium|Bélgique",
        ["FR"] = "Frankreich|France|França",
        ["LU"] = "Luxemburg|Luxembourg",
        ["IT"] = "Italien|Italy|Italia",
        ["ES"] = "Spanien|Spain|España",
        ["PL"] = "Polen|Poland",
        ["CZ"] = "Tschechien|Czechia|Česko|Czech Republic",
        ["SK"] = "Slowakei|Slovakia",
        ["HU"] = "Ungarn|Hungary",
        ["RO"] = "Rumänien|Romania",
        ["BG"] = "Bulgarien|Bulgaria",
        ["SI"] = "Slowenien|Slovenia",
        ["HR"] = "Kroatien|Croatia",
        ["RS"] = "Serbien|Serbia",
        ["BA"] = "Bosnien und Herzegowina|Bosnia and Herzegovina",
        ["ME"] = "Montenegro",
        ["MK"] = "Nordmazedonien|North Macedonia|Macedonia",
        ["AL"] = "Albanien|Albania",
        ["GR"] = "Griechenland|Greece|Ελλάδα",
        ["PT"] = "Portugal",
        ["DK"] = "Dänemark|Denmark",
        ["SE"] = "Schweden|Sweden",
        ["NO"] = "Norwegen|Norway",
        ["FI"] = "Finnland|Finland",
        ["IS"] = "Island|Iceland",
        ["LI"] = "Liechtenstein",
        ["IE"] = "Irland|Ireland",
        ["GB"] = "Großbritannien|Great Britain|United Kingdom|UK|England",
        ["XX"] = "Ausland|Foreign country|International|Internationale Lieferung",
    };

    private static readonly Dictionary<string, string> Lookup = BuildLookup();

    /// <summary>Returns the ISO alpha-2 code for a free-text country name, or null when unresolvable.</summary>
    public static string? Resolve(string? countryText)
    {
        if (string.IsNullOrWhiteSpace(countryText)) return null;
        string trimmed = countryText.Trim();

        // Already an ISO code?
        if (trimmed.Length == 2 && Lookup.Values.Any(v => v == trimmed))
            return trimmed.ToUpperInvariant();
        if (Lookup.TryGetValue(trimmed, out string? direct))
            return direct;

        foreach ((string name, string code) in Lookup)
        {
            if (name.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                return code;
        }
        return null;
    }

    private static Dictionary<string, string> BuildLookup()
    {
        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string code, string names) in NamesByCode)
        {
            foreach (string name in names.Split('|'))
                lookup[name.Trim()] = code;
        }
        return lookup;
    }
}
