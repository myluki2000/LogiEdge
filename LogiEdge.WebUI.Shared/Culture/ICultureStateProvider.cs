using System.Globalization;

namespace LogiEdge.WebUI.Shared.Culture
{
    /// <summary>
    /// Provides the current UI culture of the request (for Blazor Server circuits: of the circuit's
    /// handshake request), as resolved by the request localization middleware. Components read this
    /// for localization and culture-aware formatting; see .notes/erechnung/i18n-design.md.
    /// </summary>
    public interface ICultureStateProvider
    {
        /// <summary>Current UI culture tag (e.g. "de-DE"); null if undetermined.</summary>
        string? Culture { get; }

        /// <summary>Resolved current UI culture; falls back to "en" when undetermined.</summary>
        CultureInfo CurrentUICulture { get; }
    }
}
