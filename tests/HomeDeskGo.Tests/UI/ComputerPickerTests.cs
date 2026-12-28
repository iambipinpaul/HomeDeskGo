using System.Net;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.RemoteDesktop;
using HomeDeskGo.UI.Web.Client.Features.RemoteDesktop;
using HomeDeskGo.UI.Web.Client.Infrastructure.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace HomeDeskGo.Tests.UI;

public sealed class ComputerPickerTests
{
    [Fact]
    public async Task ForbiddenUserGetsAnAccessMessageWithoutRetryOrDesktopLinks()
    {
        var catalog = new Catalog(HttpStatusCode.Forbidden);
        await using var page = new EditorTestContext(configure: services =>
            services.AddSingleton<IRemoteDesktopApi>(catalog));
        var picker = await page.RenderAsync<InteractivePicker>();
        await page.RunAsync(() =>
        {
            string html = picker.ToHtmlString();
            Assert.Contains("Ask an administrator for access.", html);
            Assert.DoesNotContain("Try again", html);
            Assert.DoesNotContain("/desktop/", html);
        });
    }

    [Theory]
    [InlineData(HttpStatusCode.PreconditionFailed, "Reload page", true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Try again", false)]
    public async Task OnlyALoginChangeRequiresAFullReload(HttpStatusCode status, string action, bool reload)
    {
        var navigation = new PickerNavigation();
        var catalog = new Catalog(status);
        await using var page = new EditorTestContext(configure: services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton<IRemoteDesktopApi>(catalog);
        });
        await page.RenderAsync<InteractivePicker>();
        await page.RunAsync(() => page.Button(action).Click.InvokeAsync(new MouseEventArgs()));

        Assert.Equal(reload, navigation.Reloaded);
        Assert.Equal(reload ? 1 : 2, catalog.Requests);
    }

    // The HTML renderer skips the interactive picker’s initial request.
    private sealed class InteractivePicker(ApiCallService api, IRemoteDesktopApi desktops, NavigationManager navigation)
        : Computers(api, desktops, navigation)
    {
        protected override Task OnInitializedAsync() => LoadAsync();
    }

    private sealed class PickerNavigation : NavigationManager
    {
        public PickerNavigation() => Initialize("https://app.example.test/", "https://app.example.test/");
        public bool Reloaded { get; private set; }
        public override void Refresh(bool forceReload = false) => Reloaded = forceReload;
    }

    private sealed class Catalog(HttpStatusCode status) : IRemoteDesktopApi
    {
        public int Requests { get; private set; }

        public Task<Response<IReadOnlyList<ComputerSummary>>> GetComputersAsync(CancellationToken cancellationToken = default)
        {
            Requests++;
            return Task.FromResult(Response<IReadOnlyList<ComputerSummary>>.CustomError("Unavailable", (int)status));
        }
    }
}
