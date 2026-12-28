namespace HomeDeskGo.UI.Web.Client.Infrastructure.Services;

public sealed class ThemeManager(ThemeService themeService, IJSRuntime jsRuntime) : IAsyncDisposable
{
    public enum ThemePreference { Auto, Dark, Light }

    public const string CookieName = "AppTheme";
    private IJSObjectReference? module;
    private DotNetObjectReference<ThemeManager>? listener;
    private bool systemIsDark;

    public event Func<string, Task>? ThemeChangeRequested;
    public ThemePreference CurrentPreference { get; private set; } = ThemePreference.Auto;
    public ThemePreference CurrentActive => ModeFor(themeService.Theme);

    // Only accept the theme names offered by Appearance, including on the server's first render.
    public static string SupportedTheme(string? name) =>
        Themes.Free.FirstOrDefault(theme => theme.Value == name)?.Value ?? "standard";

    public async Task InitializeAsync()
    {
        if (module is not null) return;
        module = await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./Routes.razor.js");
        listener = DotNetObjectReference.Create(this);
        await module.InvokeVoidAsync("watch", listener);
    }

    [JSInvokable]
    public Task OnSystemThemeChanged(bool isDark, string? initialPreference)
    {
        systemIsDark = isDark;
        if (initialPreference is not null)
        {
            CurrentPreference = initialPreference switch
            {
                "dark" => ThemePreference.Dark,
                "light" => ThemePreference.Light,
                _ => ThemePreference.Auto
            };
        }

        return ApplyAsync(ThemeFor(CurrentPreference));
    }

    public Task SetThemePreference(ThemePreference preference)
    {
        CurrentPreference = preference;
        return ApplyAsync(ThemeFor(preference));
    }

    public Task SetDifferentThemeAsync(string name)
    {
        string theme = SupportedTheme(name);
        CurrentPreference = ModeFor(theme);
        return ApplyAsync(theme);
    }

    private string ThemeFor(ThemePreference preference)
    {
        bool dark = preference == ThemePreference.Auto ? systemIsDark : preference == ThemePreference.Dark;
        string current = SupportedTheme(themeService.Theme);
        if (current is "default" or "dark") return dark ? "dark" : "default";

        string family = current.EndsWith("-dark", StringComparison.Ordinal) ? current[..^5] : current;
        return dark ? $"{family}-dark" : family;
    }

    private static ThemePreference ModeFor(string? name) =>
        name?.EndsWith("dark", StringComparison.Ordinal) == true ? ThemePreference.Dark : ThemePreference.Light;

    private async Task ApplyAsync(string theme)
    {
        bool changed = themeService.Theme != theme;
        if (changed) themeService.SetTheme(theme);
        if (module is not null)
        {
            await module.InvokeVoidAsync("save", CurrentPreference.ToString().ToLowerInvariant(), CookieName, theme);
        }

        if (changed && ThemeChangeRequested is { } notify) await notify(theme);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await using IJSObjectReference? imported = module;
            if (imported is not null) await imported.InvokeVoidAsync("stop");
        }
        catch (JSDisconnectedException)
        {
            // The document has already closed.
        }
        finally
        {
            listener?.Dispose();
        }
    }
}
