using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LogiEdge.Shared.Units
{
    /// <summary>
    /// Registry of the supported units of measure for invoice line quantities, identified by their
    /// UN/ECE Recommendation No. 20 (CUD) code. Only the units LogiEdge actually uses are listed;
    /// extend <see cref="All"/> when more are needed. Persistence and XML emission keep the raw code string
    /// (max 3 chars); this registry is the single source of truth for which codes are valid and how they read to users.
    /// DisplayName(code, culture) is the one localization seam: UIs default to English until app-level
    /// culture switching exists (same convention as CountryCodes).
    /// </summary>
    public static class MeasureUnits
    {
        /// <summary>A supported unit: its CUD code, the canonical English name and localized display names.</summary>
        public sealed record Option(string Code, string Name)
        {
            /// <summary>Localized display names keyed by BCP-47 language tag (e.g. "de"); entries equal to the English name are omitted.</summary>
            public IReadOnlyDictionary<string, string> LocalizedNames { get; init; } = new Dictionary<string, string>();

            /// <summary>Dropdown label with the emitted CUD code visible, e.g. "Kilometers (KMT)".</summary>
            public string Label => $"{Name} ({Code})";

            /// <summary>Display name for the given culture (exact culture → two-letter language → English fallback).</summary>
            public string NameForCulture(CultureInfo? culture)
            {
                if (culture is not null)
                {
                    if (TryGetLocalized(culture.Name, out string? localized)) return localized;
                    if (TryGetLocalized(culture.TwoLetterISOLanguageName, out localized)) return localized;
                }
                return Name;
            }

            /// <summary>Dropdown label with the display name localized for the given culture.</summary>
            public string LabelForCulture(CultureInfo? culture) => $"{NameForCulture(culture)} ({Code})";

            private bool TryGetLocalized(string cultureName, out string name)
            {
                foreach ((string tag, string localizedName) in LocalizedNames)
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
        }

        /// <summary>All supported units, in dropdown order. Codes verified against the KoSIT Rec 20 codelist.</summary>
        public static readonly IReadOnlyList<Option> All =
        [
            Create("KMT", "Kilometers", "Kilometer"),
            Create("C62", "Lump sum", "Pauschale"),
            Create("H87", "Pieces", "Stück"),
            Create("HUR", "Hours", "Stunden"),
            Create("DAY", "Days", "Tage"),
            Create("TNE", "Metric tonnes", "Tonnen"),
            Create("MTQ", "Cubic meters", "Kubikmeter"),
            Create("TKM", "Tonne-kilometers", "Tonnenkilometer"),
            Create("LM", "Linear meters", "Laufende Meter"),
            Create("MTR", "Meters", "Meter"),
            Create("MTK", "Square meters", "Quadratmeter"),
            Create("LH", "Labour hours", "Mannstunden"),
        ];

        private static readonly Dictionary<string, Option> ByCode =
            All.ToDictionary(option => option.Code, StringComparer.OrdinalIgnoreCase);

        /// <summary>Finds the option for a raw (possibly legacy/free-text) code, or null when unknown.</summary>
        public static Option? FindByCode(string? code) =>
            !string.IsNullOrWhiteSpace(code) && ByCode.TryGetValue(code.Trim(), out Option? option)
                ? option
                : null;

        /// <summary>
        /// Display name for a raw code: the unit name when known (localized to the given culture), the trimmed code
        /// itself as fallback for legacy values, null for empty input.
        /// </summary>
        public static string? DisplayName(string? code, CultureInfo? culture = null)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            return FindByCode(code)?.NameForCulture(culture) ?? code.Trim();
        }

        private static Option Create(string code, string englishName, string? germanName = null)
        {
            var localizedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (germanName is not null && !string.Equals(germanName, englishName, StringComparison.Ordinal))
                localizedNames["de"] = germanName;

            return new Option(code, englishName) { LocalizedNames = localizedNames };
        }
    }
}
