using HomeDeskGo.Contracts.Common;
using HomeDeskGo.UI.Web.Client.Common.Models;

namespace HomeDeskGo.UI.Web.Client.Features.Roles;

public partial class Roles(
    ApiCallService api,
    IRolesApi rolesApi,
    DialogService dialogService) : ComponentBase, IDisposable
{
    public const string RoutePath = ApiRoutes.Roles;
    private RadzenDataGrid<RoleDto> grid = default!;
    private readonly GridQuery<RoleDto> list = new(api, rolesApi.GetRolesAsync);

    public void Dispose() => list.Dispose();

    public string IdentifierBasedOnPlacement = string.Empty;

    protected override async Task OnInitializedAsync()
    {
        IdentifierBasedOnPlacement = nameof(Roles);

        LocalAppState.CurrentPageTitle = $"Roles";

        await list.ReloadAsync();
    }

    private async Task AddRole()
    {
        object? result = await dialogService.OpenAsync<CreateOrUpdateRole>($"Add New Role",
            new Dictionary<string, object> { { "UserDetails", new RoleDto() } },
            new DialogOptions { Width = "50vw", Resizable = true, Draggable = true, Top = "5vh" });
        if (result is true)
        {
            await list.ReloadAsync();
        }
    }

    private async Task UpdateRole(RoleDto user)
    {
        object? result = await dialogService.OpenAsync<CreateOrUpdateRole>($"Update Role {user.Name}",
            new Dictionary<string, object> { { "UserDetails", user } },
            new DialogOptions { Width = "50vw", Resizable = true, Draggable = true, Top = "5vh" });
        if (result is true)
        {
            await list.ReloadAsync();
        }
    }

    private async Task DeleteRole(RoleDto roleDto)
    {
        bool? confirmed = await dialogService.Confirm(
            $"Are you sure you want to delete role '{roleDto.Name}'?",
            "Delete Role",
            new ConfirmOptions { OkButtonText = "Delete", CancelButtonText = "Cancel" });

        if (confirmed == true)
        {
            Response result = await api.CallAsync(
                () => rolesApi.DeleteRoleAsync(roleDto.Id),
                successMessage: "Role deleted successfully");

            if (!result.IsError)
            {
                await list.ReloadAsync();
            }
        }
    }

    private async Task ActionClicked(RadzenSplitButtonItem? item, RoleDto data)
    {
        if (item is { Value: PermissionAction.Update })
        {
            await UpdateRole(data);
        }
        else if (item is { Value: PermissionAction.Create })
        {
            await AddRole();
        }
        else if (item is { Value: PermissionAction.Delete })
        {
            await DeleteRole(data);
        }
    }
}
