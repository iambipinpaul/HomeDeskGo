using HomeDeskGo.UI.Web.Client.Common.Models;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;

namespace HomeDeskGo.UI.Web.Client.Common.Components.Layout;

public partial class MainLayout(
    MenuService menuService,
    LayoutService layoutService,
    IAuthenticationService authenticationService,
    ThemeService themeService,
    TooltipService tooltipService,
    ThemeManager themeManager,
    IAuthStorageService authStorageService
) : IDisposable
{
    [CascadingParameter] private Task<AuthenticationState>? AuthState { get; set; }

    private RadzenButton _wcagColorsInfo = default!;
    private RadzenButton _rtlInfo = default!;
    private bool _sidebarExpanded = true;
    private bool _configSidebarExpanded = false;
    private bool disposed;
    private long permissionVersion;

    private IEnumerable<Menu> menus = new List<Menu>();

    private ICollection<string>? cachedPermissionsAsync = new List<string>();

    protected override async Task OnInitializedAsync()
    {
        layoutService.HeadingChanged += HeadingChanged;
        authenticationService.LoginChange += LoginChanged;
        // An authorizing layout can mount while WebAssembly is still restoring the tab's credentials.
        if (AuthState is not null) await AuthState;
        if (!disposed) await RefreshMenuAsync();
    }

    private async Task RefreshMenuAsync()
    {
        long version = ++permissionVersion;
        ICollection<string>? permissions = await authStorageService.GetCachedPermissionsAsync();
        if (disposed || version != permissionVersion) return;

        cachedPermissionsAsync = permissions ?? [];
        menus = menuService.Menus;
    }

    private async void LoginChanged(string? name)
    {
        try
        {
            await InvokeAsync(async () =>
            {
                if (disposed) return;
                await RefreshMenuAsync();
                if (!disposed) StateHasChanged();
            });
        }
        catch (Exception error)
        {
            if (!disposed) await DispatchExceptionAsync(error);
        }
    }

    private void FilterPanelMenu(ChangeEventArgs args)
    {
        string? term = args.Value?.ToString();
        menus = string.IsNullOrEmpty(term) ? menuService.Menus : menuService.Filter(term);
    }


    private void HeadingChanged(object? sender, EventArgs e) => InvokeAsync(() =>
    {
        if (!disposed) StateHasChanged();
    });

    public void Dispose()
    {
        disposed = true;
        layoutService.HeadingChanged -= HeadingChanged;
        authenticationService.LoginChange -= LoginChanged;
    }

}
