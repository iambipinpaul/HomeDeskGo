using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Enums;
using HomeDeskGo.UI.Web.Client.Common.Models;

namespace HomeDeskGo.UI.Web.Client.Features.Tenants;

public partial class Tenants(
    ApiCallService api,
    ITenantsApi tenantsApi,
    DialogService dialogService,
    NavigationManager navigationManager,
    AppUrls urls
) : ComponentBase, IDisposable
{
    public const string RoutePath = ApiRoutes.Tenants;
    private RadzenDataGrid<TenantDto> grid = default!;
    private readonly GridQuery<TenantDto> list = new(api, tenantsApi.GetTenantsAsync);

    public void Dispose() => list.Dispose();

    protected override async Task OnInitializedAsync()
    {
        if (TenantSettings.TenancyMode == TenancyMode.Single)
        {
            navigationManager.NavigateTo("/not-found");
            return;
        }

        LocalAppState.CurrentPageTitle = $"Tenants";

        await list.ReloadAsync();
    }

    private async Task Add()
    {
        object? result = await dialogService.OpenAsync<CreateOrUpdateTenant>($"Add New Tenant",
            new Dictionary<string, object> { { "TenantInput", new TenantDto() } },
            new DialogOptions { Width = "40vw", Resizable = true, Draggable = true, Top = "5vh" });
        if (result is true)
        {
            await list.ReloadAsync();
        }
    }

    private async Task Update(TenantDto tenant)
    {
        object? result = await dialogService.OpenAsync<CreateOrUpdateTenant>($"Update Tenant {tenant.Name}",
            new Dictionary<string, object> { { "TenantInput", tenant } },
            new DialogOptions { Width = "40vw", Resizable = true, Draggable = true, Top = "5vh" });
        if (result is true)
        {
            await list.ReloadAsync();
        }
    }

    private async Task Delete(TenantDto input)
    {
        bool? confirmed = await dialogService.Confirm(
            $"Are you sure you want to delete tenant '{input.Name}'?",
            "Delete Tenant",
            new ConfirmOptions { OkButtonText = "Delete", CancelButtonText = "Cancel" });

        if (confirmed == true && !string.IsNullOrWhiteSpace(input.Id))
        {
            Response result = await api.CallAsync(
                () => tenantsApi.DeleteTenantAsync(input.Id),
                successMessage: "Tenant deleted successfully");

            if (!result.IsError)
            {
                await list.ReloadAsync();
            }
        }
    }

    private async Task ActionClicked(RadzenSplitButtonItem? item, TenantDto data)
    {
        if (item is { Value: PermissionAction.Update })
        {
            await Update(data);
        }
        else if (item is { Value: PermissionAction.Create })
        {
            await Add();
        }
        else if (item is { Value: PermissionAction.Delete })
        {
            await Delete(data);
        }
    }
}
