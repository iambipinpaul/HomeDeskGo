using HomeDeskGo.Contracts.Common;
using HomeDeskGo.UI.Web.Client.Common.Models;

namespace HomeDeskGo.UI.Web.Client.Features.Users;

public partial class Users(
    DialogService dialogService,
    ApiCallService api,
    IUsersApi usersApi
) : ComponentBase, IDisposable
{
    public const string RoutePath = ApiRoutes.Users;
    private RadzenDataGrid<UserDto> grid = default!;
    private readonly GridQuery<UserDto> list = new(api, usersApi.GetUsersAsync);

    public void Dispose() => list.Dispose();

    protected override async Task OnInitializedAsync()
    {
        LocalAppState.CurrentPageTitle = "Users";

        await list.ReloadAsync();
    }

    private async Task AddUser()
    {
        object? result = await dialogService.OpenAsync<CreateOrUpdateUser>($"Add New User",
            new Dictionary<string, object> { { "UserInput", new UserDto() } },
            new DialogOptions { Width = "40vw", Resizable = true, Draggable = true, Top = "5vh" });
        if (result is true)
        {
            await list.ReloadAsync();
        }
    }

    private async Task UpdateUser(UserDto user)
    {
        object? result = await dialogService.OpenAsync<CreateOrUpdateUser>($"Update User {user.FirstName}",
            new Dictionary<string, object> { { "UserInput", user } },
            new DialogOptions { Width = "40vw", Resizable = true, Draggable = true, Top = "5vh" });
        if (result is true)
        {
            await list.ReloadAsync();
        }
    }

    private async Task DeleteUser(UserDto user)
    {
        bool? confirmed = await dialogService.Confirm(
            $"Are you sure you want to delete user '{user.FirstName} {user.LastName}'?",
            "Delete User",
            new ConfirmOptions { OkButtonText = "Delete", CancelButtonText = "Cancel" });

        if (confirmed == true)
        {
            Response result = await api.CallAsync(
                () => usersApi.DeleteUserAsync(user.Id),
                successMessage: "User deleted successfully");

            if (!result.IsError)
            {
                await list.ReloadAsync();
            }
        }
    }

    private async Task ActionClicked(RadzenSplitButtonItem? item, UserDto data)
    {
        if (item is { Value: PermissionAction.Update })
        {
            await UpdateUser(data);
        }
        else if (item is { Value: PermissionAction.Create })
        {
            await AddUser();
        }
        else if (item is { Value: PermissionAction.Delete })
        {
            await DeleteUser(data);
        }
    }
}
