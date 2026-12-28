namespace HomeDeskGo.UI.Web.Client.Features.Appearance;

public partial class AppearancePage(
    ThemeService themeService,
    ThemeManager themeManager
) : ComponentBase
{
    private async Task ChangeThemeAsync(string value) => await themeManager.SetDifferentThemeAsync(value);

    private void ChangeRightToLeft(bool value) => themeService.SetRightToLeft(value);

    private void ChangeWcag(bool value) => themeService.SetWcag(value);
}
