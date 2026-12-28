using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Contracts.Auth;
using HomeDeskGo.UI.Web.Client.Features.Auth.Common;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;
using Microsoft.AspNetCore.WebUtilities;

namespace HomeDeskGo.UI.Web.Client.Features.Auth;

public partial class GoogleCallback(IAuthenticationService authenticationService, NavigationManager navigationManager,
    Blazored.SessionStorage.ISessionStorageService sessionStorage) : ComponentBase, IDisposable
{
    private bool _disposed;

    public void Dispose() => _disposed = true;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;

        try
        {
            Uri uri = navigationManager.ToAbsoluteUri(navigationManager.Uri);
            var values = QueryHelpers.ParseQuery(uri.Fragment.TrimStart('#'));
            string handoff = values.GetValueOrDefault("handoff").ToString();
            string? nonce = await sessionStorage.GetItemAsStringAsync("krafter-google-browser-nonce");
            if (_disposed) return;
            if (string.IsNullOrWhiteSpace(handoff) || string.IsNullOrWhiteSpace(nonce))
            {
                navigationManager.NavigateTo("/login?error=invalid-google-state", replace: true);
                return;
            }

            await sessionStorage.RemoveItemAsync("krafter-google-browser-nonce");
            if (_disposed) return;

            string returnUrl = LocalReturnPath.Normalize(values.GetValueOrDefault("returnUrl").ToString());
            bool complete = await authenticationService.LoginAsync(new TokenRequest
            {
                IsExternalLogin = true,
                GoogleHandoff = handoff,
                GoogleBrowserNonce = nonce
            });
            if (_disposed) return;

            if (complete)
            {
                navigationManager.NavigateAfterSignIn(returnUrl, replace: true);
                return;
            }

            // Keep pending MFA in the current WebAssembly scope until verification succeeds.
            navigationManager.NavigateTo(QueryHelpers.AddQueryString("/login", "ReturnUrl", returnUrl), replace: true);
        }
        catch (Exception)
        {
            if (!_disposed)
                navigationManager.NavigateTo("/login?error=google-auth-failed", replace: true);
        }
    }
}
