using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Enums;
using HomeDeskGo.UI.Web.Client.Common.Models;

namespace HomeDeskGo.UI.Web.Client.Infrastructure.Services;

public class MenuService
{
    private Menu[] allMenus = new[]
    {
        new Menu
        {
            Name = "Computers",
            Path = "/",
            Icon = "desktop_windows",
            Permission = PermissionDefinition.NameFor(PermissionAction.Connect, PermissionResource.RemoteDesktop),
            Tags = new[] { "computers", "desktop", "remote" }
        },
        new Menu
        {
            Name = "Account",
            Icon = "account_circle",
            Children = new[]
            {
                new Menu
                {
                    Name = "Passkeys",
                    Path = "account/passkeys",
                    Icon = "key",
                    Tags = new[] { "security", "passkeys", "sign-in" }
                },
                new Menu
                {
                    Name = "Two-factor authentication",
                    Path = "account/two-factor",
                    Icon = "security",
                    Tags = new[] { "security", "2fa", "authenticator" }
                },
                new Menu
                {
                    Name = "Users",
                    Path = ApiRoutes.Users,
                    Icon = "people",
                    Tags = new[] { "users", "accounts", "profiles", "authentication" },
                    Permission = PermissionDefinition.NameFor(PermissionAction.View, PermissionResource.Users)
                },
                new Menu
                {
                    Name = "Roles",
                    Path = ApiRoutes.Roles,
                    Icon = "admin_panel_settings",
                    Tags = new[] { "roles", "permissions", "access control", "user groups" },
                    Permission = PermissionDefinition.NameFor(PermissionAction.View, PermissionResource.Roles)
                }
            }
        },
        new Menu
        {
            Name = "Tenants",
            Path = ApiRoutes.Tenants,
            Icon = "business",
            Permission = PermissionDefinition.NameFor(PermissionAction.View, PermissionResource.Tenants),
            Tags = new[] { "tenants", "multi-tenancy", "organizations", "clients" }
        }
    };

    public IEnumerable<Menu> Menus =>
        TenantSettings.TenancyMode == TenancyMode.Single
            ? allMenus.Where(menu => menu.Path != ApiRoutes.Tenants)
            : allMenus;

    public static bool IsVisible(Menu menu, ICollection<string>? permissions)
    {
        if (!string.IsNullOrWhiteSpace(menu.Permission) && permissions?.Contains(menu.Permission) != true)
        {
            return false;
        }

        return menu.Children?.Any() == true
            ? menu.Children.Any(child => IsVisible(child, permissions))
            : !string.IsNullOrWhiteSpace(menu.Path);
    }

    public IEnumerable<Menu> Filter(string term)
    {
        if (string.IsNullOrEmpty(term))
        {
            return allMenus;
        }

        bool Contains(string value) => value != null && value.Contains(term, StringComparison.OrdinalIgnoreCase);
        bool Filter(Menu menu) => Contains(menu.Name) || (menu.Tags != null && menu.Tags.Any(Contains));
        bool DeepFilter(Menu menu) => Filter(menu) || menu.Children?.Any(Filter) == true;

        return Menus.Where(category => category.Children?.Any(DeepFilter) == true || Filter(category))
            .Select(category => new Menu
            {
                Name = category.Name,
                Path = category.Path,
                Icon = category.Icon,
                Permission = category.Permission,
                Expanded = true,
                Children = category.Children?.Where(DeepFilter).Select(menu => new Menu
                {
                    Name = menu.Name,
                    Path = menu.Path,
                    Icon = menu.Icon,
                    Expanded = true,
                    Permission = menu.Permission,
                    Children = menu.Children
                }).ToArray()
            }).ToList();
    }
}
