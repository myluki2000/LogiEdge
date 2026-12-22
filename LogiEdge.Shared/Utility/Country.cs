using System.Collections.Generic;

namespace LogiEdge.Shared.Utility
{
    /// <summary>
    /// Immutable country descriptor: ISO 3166-1 alpha-2 code, canonical English name and localized display names.
    /// LocalizedNames is keyed by BCP-47 language tag (e.g. "de"); entries whose name equals the English
    /// name are omitted.
    /// </summary>
    public sealed class Country
    {
        /// <summary>ISO 3166-1 alpha-2 code, e.g. "DE".</summary>
        public required string IsoCode { get; init; }

        /// <summary>Canonical English display name, e.g. "Germany".</summary>
        public required string EnglishName { get; init; }

        /// <summary>Localized display names keyed by BCP-47 language tag (e.g. "de" → "Deutschland").</summary>
        public IReadOnlyDictionary<string, string> LocalizedNames { get; init; } = new Dictionary<string, string>();
    }
}
