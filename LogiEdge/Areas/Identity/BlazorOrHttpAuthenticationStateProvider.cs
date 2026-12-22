
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;

namespace LogiEdge.Areas.Identity
{
    public class BlazorOrHttpAuthenticationStateProvider
        : AuthenticationStateProvider,
          IHostEnvironmentAuthenticationStateProvider,
          IDisposable
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly RevalidatingIdentityAuthenticationStateProvider<IdentityUser> _revalidating;

        public BlazorOrHttpAuthenticationStateProvider(
            IHttpContextAccessor httpContextAccessor,
            RevalidatingIdentityAuthenticationStateProvider<IdentityUser> revalidating)
        {
            _httpContextAccessor = httpContextAccessor;
            _revalidating = revalidating;

            // Forward authentication state changes from Identity.
            _revalidating.AuthenticationStateChanged +=
                OnAuthenticationStateChanged;
        }

        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var httpContext = _httpContextAccessor.HttpContext;

            // HTTP request: cookie, API token, or anonymous user.
            if (httpContext != null)
            {
                return Task.FromResult(
                    new AuthenticationState(httpContext.User));
            }

            // Blazor circuit: use the initialized Identity provider.
            return _revalidating.GetAuthenticationStateAsync();
        }

        // Blazor calls this during circuit initialization.
        public void SetAuthenticationState(
            Task<AuthenticationState> authenticationStateTask)
        {
            _revalidating.SetAuthenticationState(authenticationStateTask);
        }

        private void OnAuthenticationStateChanged(
            Task<AuthenticationState> authenticationStateTask)
        {
            NotifyAuthenticationStateChanged(authenticationStateTask);
        }

        public void Dispose()
        {
            _revalidating.AuthenticationStateChanged -=
                OnAuthenticationStateChanged;
        }
    }
}
