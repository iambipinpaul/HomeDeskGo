namespace HomeDeskGo.UI.Web.Components;

public partial class App(ThemeService themeService)
{
    [CascadingParameter] private HttpContext? HttpContext { get; set; }

    protected override void OnInitialized()
    {
        string? saved = HttpContext?.Request.Cookies[ThemeManager.CookieName];
        themeService.SetTheme(ThemeManager.SupportedTheme(saved), triggerChange: false);
    }
}
