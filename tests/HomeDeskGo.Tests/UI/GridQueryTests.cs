using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Roles;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Radzen;
using Radzen.Blazor;
using RolesPage = HomeDeskGo.UI.Web.Client.Features.Roles.Roles;

namespace HomeDeskGo.Tests.UI;

public sealed class GridQueryTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OnlyTheLatestLiveGridQueryCanPublishRowsOrClearLoading(bool latestFirst, bool dispose)
    {
        await using var page = new EditorTestContext();
        page.Roles.Items.Clear();
        RenderFragment content = builder =>
        {
            builder.OpenComponent<RolesPage>(0);
            builder.CloseComponent();
        };
        var root = await page.BeginAsync<CascadingValue<Task<AuthenticationState>>>(new()
        {
            [nameof(CascadingValue<Task<AuthenticationState>>.Value)] = new EditorAuthenticationState([]).GetAuthenticationStateAsync(),
            [nameof(CascadingValue<Task<AuthenticationState>>.ChildContent)] = content
        });
        await root.QuiescenceTask;
        var grid = Assert.Single(page.All.OfType<RadzenDataGrid<RoleDto>>());
        var pending = new List<(GetRequestInput Query, TaskCompletionSource<Response<PaginationResponse<RoleDto>>> Reply)>();
        page.Roles.Load = query =>
        {
            var reply = new TaskCompletionSource<Response<PaginationResponse<RoleDto>>>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending.Add((query, reply));
            return reply.Task;
        };

        await page.RunAsync(async () =>
        {
            Task older = grid.LoadData.InvokeAsync(new LoadDataArgs { Skip = 0, Top = 10, OrderBy = "Name asc" });
            Task latest = grid.LoadData.InvokeAsync(new LoadDataArgs { Skip = 10, Top = 10, OrderBy = "Name desc" });
            Assert.Equal(2, pending.Count);
            Assert.Equal(0, pending[0].Query.SkipCount);
            Assert.Equal("Name asc", pending[0].Query.OrderBy);
            Assert.Equal(10, pending[1].Query.SkipCount);
            Assert.Equal("Name desc", pending[1].Query.OrderBy);
            Assert.True(grid.IsLoading);
            if (dispose) Assert.Single(page.All.OfType<RolesPage>()).Dispose();

            async Task CompleteAsync(int index)
            {
                var (query, reply) = pending[index];
                reply.SetResult(Response<PaginationResponse<RoleDto>>.Success(new(
                    [new RoleDto { Id = index.ToString(), Name = query.OrderBy }], 20, query.SkipCount, query.MaxResultCount)));
                await (index == 0 ? older : latest);
            }

            await CompleteAsync(latestFirst ? 1 : 0);
            Assert.Equal(dispose || !latestFirst, grid.IsLoading);
            await CompleteAsync(latestFirst ? 0 : 1);
            Assert.Equal(dispose, grid.IsLoading);
            if (dispose) Assert.Empty(grid.Data);
            else Assert.Equal("Name desc", Assert.Single(grid.Data).Name);
        });
    }
}
