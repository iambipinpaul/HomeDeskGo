namespace HomeDeskGo.UI.Web.Client.Features.Auth.Common;

internal static class SignInNavigation
{
    public static void NavigateAfterSignIn(this NavigationManager navigation, string safeReturnUrl, bool replace = false)
    {
        // Desktop pages use the server router and require document-level isolation headers.
        bool desktop = safeReturnUrl.StartsWith("/desktop/", StringComparison.OrdinalIgnoreCase);
        navigation.NavigateTo(safeReturnUrl, forceLoad: desktop, replace: replace);
    }
}
