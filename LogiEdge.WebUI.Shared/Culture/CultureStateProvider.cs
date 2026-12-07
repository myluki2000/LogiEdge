using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Localization;

namespace LogiEdge.WebUI.Shared.Culture
{
    /// <summary>
    /// Scoped implementation of ICultureStateProvider. Reads the culture from the request's
    /// IRequestCultureFeature, which the request localization middleware populates (for Blazor
    /// Server circuits that is the WebSocket handshake request).
    /// </summary>
    public class CultureStateProvider : ICultureStateProvider
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        public CultureStateProvider(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        /// <inheritdoc />
        public string? Culture =>
            _httpContextAccessor.HttpContext?.Features.Get<IRequestCultureFeature>()?.RequestCulture?.UICulture?.Name;

        /// <inheritdoc />
        public CultureInfo CurrentUICulture =>
            CultureInfo.GetCultureInfo(string.IsNullOrEmpty(Culture) ? "en" : Culture);
    }
}
