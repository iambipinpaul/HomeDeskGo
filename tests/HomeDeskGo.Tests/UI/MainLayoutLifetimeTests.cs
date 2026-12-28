using HomeDeskGo.Contracts.Contracts.Auth;
using HomeDeskGo.UI.Web.Client.Common.Components.Layout;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Client.Infrastructure.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace HomeDeskGo.Tests.UI;

public sealed class MainLayoutLifetimeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemountLeavesOnlyTheActiveLayoutListening(bool unmountDuringLoad)
    {
        var auth = new LayoutAuthentication();
        var layout = new LayoutService();
        await using var page = new EditorTestContext(configure: services =>
        {
            services.AddSingleton(auth);
            services.AddSingleton(layout);
        });
        if (!unmountDuringLoad) auth.InitialPermissions.SetResult([]);
        var root = await page.BeginAsync<LayoutHost>(new());
        var host = Assert.Single(page.All.OfType<LayoutHost>());
        Assert.Equal(1, auth.PermissionReads);
        await page.RunAsync(() => host.ShowLayout(false));
        auth.InitialPermissions.TrySetResult([]);
        await root.QuiescenceTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, auth.SubscriberCount);

        await page.RunAsync(() =>
        {
            host.ShowLayout(true);
            Assert.Equal(1, auth.SubscriberCount);
            Assert.Equal(2, auth.PermissionReads);
            var active = page.All.OfType<LayoutProbe>().Last();
            int renders = active.Renders;
            auth.NotifyLogin();
            Assert.Equal(3, auth.PermissionReads);
            Assert.Equal(renders + 1, active.Renders);
            layout.UpdateHeading(EventArgs.Empty);
            Assert.Equal(renders + 2, active.Renders);
            host.ShowLayout(false);
            Assert.Equal(0, auth.SubscriberCount);
        });
    }

    private sealed class LayoutHost : ComponentBase
    {
        private bool visible = true;

        public void ShowLayout(bool show)
        {
            visible = show;
            StateHasChanged();
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (!visible) return;
            builder.OpenComponent<LayoutProbe>(0);
            builder.CloseComponent();
        }
    }

    // Exercise the layout lifecycle without mounting unrelated Radzen controls.
    private sealed class LayoutProbe(LayoutService layout, LayoutAuthentication auth)
        : MainLayout(new MenuService(), layout, auth, null!, null!, null!, auth)
    {
        public int Renders { get; private set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder) => Renders++;
    }

    private sealed class LayoutAuthentication : IAuthenticationService, IAuthStorageService
    {
        public TaskCompletionSource<ICollection<string>?> InitialPermissions { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int PermissionReads { get; private set; }
        public int SubscriberCount => LoginChange?.GetInvocationList().Length ?? 0;
        public event Action<string?>? LoginChange;
        public void NotifyLogin() => LoginChange?.Invoke("test");
        public ValueTask<ICollection<string>?> GetCachedPermissionsAsync()
        {
            PermissionReads++;
            return new(InitialPermissions.Task);
        }

        public TwoFactorChallengeResponse? PendingChallenge => null;
        public string? ErrorMessage => null;
        public Task<bool> LoginAsync(TokenRequest model) => throw new NotSupportedException();
        public Task<bool> LoginWithPasskeyAsync(PasskeyLoginRequest request) => throw new NotSupportedException();
        public Task<bool> LogoutAsync(string methodName, long? expectedSessionVersion = null) => throw new NotSupportedException();
        public Task<bool> VerifyTwoFactorAsync(string code, bool recovery) => throw new NotSupportedException();
        public void CancelTwoFactor() => throw new NotSupportedException();
        public Task<bool> RefreshAsync() => throw new NotSupportedException();
        public ValueTask<string?> GetCachedAuthTokenAsync() => throw new NotSupportedException();
        public ValueTask<string?> GetCachedRefreshTokenAsync() => throw new NotSupportedException();
        public ValueTask<DateTime> GetAuthTokenExpiryDate() => throw new NotSupportedException();
        public ValueTask<DateTime> GetRefreshTokenExpiryDate() => throw new NotSupportedException();
        public ValueTask CacheAuthTokens(TokenResponse tokenResponse) => throw new NotSupportedException();
        public Task ClearCacheAsync() => throw new NotSupportedException();
    }
}
