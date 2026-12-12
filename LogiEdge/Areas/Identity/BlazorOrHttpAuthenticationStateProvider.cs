using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace LogiEdge.Areas.Identity
{
    /// <summary>
    /// Scoped AuthenticationStateProvider bridging plain HTTP requests and Blazor circuits: inside an
    /// HTTP request it reports HttpContext.User (cookie or API token), otherwise it delegates to the
    /// revalidating Identity provider (Blazor circuit state, unchanged). This keeps the Phase 3 pattern -
    /// services resolve the acting user themselves via AuthenticationStateProvider - working for
    /// token-authenticated API calls. See .notes/auth-token.md \u00a74.3.
    /// </summary>
    public class BlazorOrHttpAuthenticationStateProvider(
        IHttpContextAccessor httpContextAccessor,
        RevalidatingIdentityAuthenticationStateProvider<IdentityUser> revalidating)
        : AuthenticationStateProvider
    {
        public override async Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var httpContext = httpContextAccessor.HttpContext;

            // HTTP request: cookie, API token, or anonymous user.
            if (httpContext != null)
            {
                return new AuthenticationState(httpContext.User);
            }

            // Blazor circuit: delegate to Identity's provider.
            return await revalidating.GetAuthenticationStateAsync();
        }
    }
}
