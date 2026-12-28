using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;

namespace HomeDeskGo.UI.Web.Client.Common.Components.Layout;

public partial class TopRight(
    IAuthenticationService authenticationService,
    NavigationManager navigationManager,
    AccountSecurityNavigationGuard securityNavigationGuard,
    NotificationService notificationService
) : ComponentBase
{
    [Parameter] public bool ForceLoad { get; set; }
    [Parameter] public EventCallback OnNavigating { get; set; }

    private async Task SplitButtonClick(RadzenSplitButtonItem? item)
    {
        if (item is { Value: "Logout" })
        {
            if (securityNavigationGuard.BlockingMessage is { } message)
            {
                notificationService.Notify(NotificationSeverity.Warning, "Stay on this page", message);
                return;
            }

            if (!await authenticationService.LogoutAsync("SplitButtonClick 20"))
            {
                notificationService.Notify(NotificationSeverity.Error, "Sign-out failed", authenticationService.ErrorMessage);
                return;
            }
            await OnNavigating.InvokeAsync();
        }
        else if (item is { Value: "ChangePassword" })
        {
            navigationManager.NavigateTo(
                $"/account/change-password?ReturnUrl={navigationManager.ToBaseRelativePath(navigationManager.Uri)}",
                forceLoad: ForceLoad);
        }
        else if (item is { Value: "Appearance" })
        {
            navigationManager.NavigateTo("/appearance", forceLoad: ForceLoad);
        }
    }

    private async Task NavigateToLogin()
    {
        await OnNavigating.InvokeAsync();
        navigationManager.NavigateTo("/login", forceLoad: ForceLoad);
    }
}
