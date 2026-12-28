using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Contracts.Auth;
using HomeDeskGo.UI.Web.Client.Features.Auth;
using HomeDeskGo.UI.Web.Client.Features.Roles;
using HomeDeskGo.UI.Web.Client.Features.Users;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Client.Infrastructure.Http;
using HomeDeskGo.UI.Web.Client.Infrastructure.Refit;
using HomeDeskGo.UI.Web.Client.Infrastructure.Services;
using HomeDeskGo.UI.Web.Client;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeDeskGo.Tests.Auth;

public sealed class RefitRefreshCoordinationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task FeatureClientsAndRootServiceShareBrowserRefreshCoordination()
    {
        Guid session = Guid.NewGuid();
        TokenResponse freshTokens = TokenTestData.Create(sessionId: session);
        var storage = new TokenStorage(TokenTestData.Create(expired: true, sessionId: session));
        var api = new BlockingAuthApi(freshTokens);
        var observations = new RefreshObservations();
        var sentTokens = new ConcurrentBag<string?>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new AppUrls
        {
            RootUiUrl = "https://localhost:5002",
            ApiBaseUrl = "https://localhost:5001"
        });
        services.AddSingleton<NavigationManager, BrowserNavigationManager>();
        services.AddSingleton<IFormFactor, FormFactor>();
        services.AddSingleton<IAuthStorageService>(storage);
        services.AddSingleton<IAuthApiService>(api);
        services.AddSingleton(observations);
        services.AddScoped<TenantIdentifier>();
        services.AddUIServices();
        services.AddSingleton<TokenRefreshCoordinator>();
        services.AddScoped<IAuthenticationService, ForwardingAuthenticationService>();
        services.ConfigureHttpClientDefaults(builder => builder.ConfigurePrimaryHttpMessageHandler(
            () => new RecordingTransport(sentTokens)));
        services.AddApiRefitClients();

        await using ServiceProvider provider = services.BuildServiceProvider();
        IUsersApi users = provider.GetRequiredService<IUsersApi>();
        IRolesApi roles = provider.GetRequiredService<IRolesApi>();
        AuthTokenService rootTokens = provider.GetRequiredService<AuthTokenService>();

        Task usersRequest = users.GetUsersAsync(new GetRequestInput());
        await api.Started.Task.WaitAsync(Timeout);
        Task rolesRequest = roles.GetRolesAsync(new GetRequestInput());
        await observations.BothClientsStarted.Task.WaitAsync(Timeout);
        Task<bool> rootRefresh = rootTokens.RefreshAsync();

        try
        {
            Assert.False(rootRefresh.IsCompleted);
            Assert.Equal(2, observations.Services.Distinct().Count());
            Assert.DoesNotContain(rootTokens, observations.Services);
        }
        finally
        {
            api.AllowRefresh.TrySetResult();
        }

        await Task.WhenAll(usersRequest, rolesRequest, rootRefresh).WaitAsync(Timeout);
        Assert.True(await rootRefresh);
        Assert.Equal(1, api.RefreshCount);
        Assert.Equal(2, sentTokens.Count);
        Assert.All(sentTokens, token => Assert.Equal(freshTokens.Token, token));
        Assert.Equal(freshTokens.RefreshToken, storage.Tokens.RefreshToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MfaRefreshesBeforeSendingButOnlyRetriesStatusReadsAsync(bool mutation)
    {
        Guid session = Guid.NewGuid();
        var storage = new TokenStorage(TokenTestData.Create(expired: true, sessionId: session));
        TokenResponse refreshed = TokenTestData.Create(sessionId: session);
        var api = new BlockingAuthApi(refreshed);
        api.AllowRefresh.TrySetResult();
        using var coordinator = new TokenRefreshCoordinator();
        var tokens = new AuthTokenService(api, storage, coordinator);
        var authentication = new ForwardingAuthenticationService(tokens, new RefreshObservations());
        var transport = new SessionChangeTransport(storage) { Replacement = TokenTestData.Create(sessionId: session) };
        using var client = new HttpClient(new RefitAuthHandler(storage, authentication, NullLogger<RefitAuthHandler>.Instance)
        {
            InnerHandler = transport
        }) { BaseAddress = new Uri("https://ui.example") };
        ITwoFactorApi twoFactor = Refit.RestService.For<ITwoFactorApi>(client);

        if (mutation)
        {
            Response result = await AuthApiErrors.CallAsync(() => twoFactor.DisableAsync(new() { Code = "012345" }));
            Assert.Equal(401, result.StatusCode);
            Assert.Equal(refreshed.Token, Assert.Single(transport.SentTokens));
        }
        else
        {
            var result = await twoFactor.StatusAsync();
            Assert.False(result.IsError);
            Assert.Equal(new string?[] { refreshed.Token, transport.Replacement.Token }, transport.SentTokens);
        }
        Assert.Equal(1, api.RefreshCount);
    }

    [Theory]
    [InlineData("PUT", "another-account", false)]
    [InlineData("PUT", "first", true)]
    [InlineData("POST", "first", true)]
    [InlineData("DELETE", "first", true)]
    [InlineData("PATCH", "first", true)]
    [InlineData("GET", "first", false)]
    [InlineData("GET", "another-account", true)]
    [InlineData("HEAD", "another-account", false)]
    public async Task UnauthorizedMutationsAndReadsFromAnotherLoginAreNeverReplayed(
        string method, string replacementUser, bool reuseSessionId)
    {
        Guid session = Guid.NewGuid();
        var storage = new TokenStorage(TokenTestData.Create("first", sessionId: session));
        using var coordinator = new TokenRefreshCoordinator();
        var api = new BlockingAuthApi(TokenTestData.Create());
        api.AllowRefresh.TrySetResult();
        var auth = new ForwardingAuthenticationService(
            new AuthTokenService(api, storage, coordinator), new RefreshObservations());
        var transport = new SessionChangeTransport(storage)
        {
            Replacement = TokenTestData.Create(replacementUser, sessionId: reuseSessionId ? session : Guid.NewGuid())
        };
        using var client = new HttpClient(new RefitAuthHandler(storage, auth, NullLogger<RefitAuthHandler>.Instance)
        {
            InnerHandler = transport
        }) { BaseAddress = new Uri("https://ui.example") };

        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/users/example");
        if (method is "PUT" or "POST" or "PATCH") request.Content = new StringContent("{}");
        using HttpResponseMessage response = await client.SendAsync(request);

        // Report the decision without printing any token values in test output.
        Assert.False(Assert.Single(transport.SentTokens.Select(token => token == transport.Replacement.Token)));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LoginChangeDuringPreflightStopsTheFirstSend()
    {
        Guid session = Guid.NewGuid();
        var storage = new TokenStorage(TokenTestData.Create(expired: true, sessionId: session));
        using var coordinator = new TokenRefreshCoordinator();
        var api = new BlockingAuthApi(TokenTestData.Create(sessionId: session));
        var auth = new ForwardingAuthenticationService(
            new AuthTokenService(api, storage, coordinator), new RefreshObservations());
        var sent = new ConcurrentBag<string?>();
        using var client = new HttpClient(new RefitAuthHandler(storage, auth, NullLogger<RefitAuthHandler>.Instance)
        {
            InnerHandler = new RecordingTransport(sent)
        }) { BaseAddress = new Uri("https://ui.example") };

        using var content = new StringContent("{}");
        Task<HttpResponseMessage> update = client.PutAsync("/api/users/example", content);
        await api.Started.Task.WaitAsync(Timeout);
        await storage.CacheAuthTokens(TokenTestData.Create(sessionId: Guid.NewGuid()));
        api.AllowRefresh.TrySetResult();

        using HttpResponseMessage response = await update.WaitAsync(Timeout);
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<Response>())!.IsError);
        Assert.Empty(sent);
    }

    private sealed class SessionChangeTransport(TokenStorage storage) : HttpMessageHandler
    {
        public List<string?> SentTokens { get; } = [];
        public required TokenResponse Replacement { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            SentTokens.Add(request.Headers.Authorization?.Parameter);
            if (SentTokens.Count == 1)
            {
                await storage.CacheAuthTokens(Replacement);
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    RequestMessage = request,
                    Content = JsonContent.Create(Response.Unauthorized("Verification failed."))
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = JsonContent.Create(Response<TwoFactorStatusResponse>.Success(new(true, 1, true)))
            };
        }
    }

    private sealed class RefreshObservations
    {
        public ConcurrentBag<AuthTokenService> Services { get; } = [];
        public TaskCompletionSource BothClientsStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Record(AuthTokenService service)
        {
            Services.Add(service);
            if (Services.Count == 2)
            {
                BothClientsStarted.TrySetResult();
            }
        }
    }

    private sealed class ForwardingAuthenticationService(
        AuthTokenService tokens,
        RefreshObservations observations) : IAuthenticationService
    {
        public TwoFactorChallengeResponse? PendingChallenge => null;
        public string? ErrorMessage => null;
        public Task<bool> VerifyTwoFactorAsync(string code, bool recovery) =>
            throw new NotSupportedException("This test double does not exercise MFA.");
        public void CancelTwoFactor() =>
            throw new NotSupportedException("This test double does not exercise MFA.");

        public event Action<string?>? LoginChange { add { } remove { } }

        public Task<bool> RefreshAsync()
        {
            observations.Record(tokens);
            return tokens.RefreshAsync();
        }

        public Task<bool> LoginWithPasskeyAsync(PasskeyLoginRequest request) => throw new NotSupportedException();
        public Task<bool> LoginAsync(TokenRequest model) => throw new NotSupportedException();
        public Task<bool> LogoutAsync(string methodName, long? expectedSessionVersion = null) => throw new NotSupportedException();
    }

    private sealed class BrowserNavigationManager : NavigationManager
    {
        public BrowserNavigationManager() => Initialize("https://localhost:5002/", "https://localhost:5002/users");

        protected override void NavigateToCore(string uri, bool forceLoad) => throw new NotSupportedException();
    }

    private sealed class RecordingTransport(ConcurrentBag<string?> sentTokens) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            sentTokens.Add(request.Headers.Authorization?.Parameter);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"isError\":false,\"statusCode\":200}", Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class BlockingAuthApi(TokenResponse refreshed) : IAuthApiService
    {
        public Task<Response<TokenResponse>> CompleteTwoFactorAsync(TwoFactorRequest request, CancellationToken cancellation) =>
            throw new NotSupportedException("This test double does not exercise MFA.");

        private int _refreshCount;
        public int RefreshCount => _refreshCount;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowRefresh { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Response<TokenResponse>> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellation)
        {
            Interlocked.Increment(ref _refreshCount);
            Started.TrySetResult();
            await AllowRefresh.Task.WaitAsync(Timeout, cancellation);
            return Response<TokenResponse>.Success(refreshed);
        }

        public Task<Response<LoginResponse>> CreateTokenAsync(TokenRequest request, CancellationToken cancellation) => throw new NotSupportedException();
        public Task<Response<LoginResponse>> ExternalAuthAsync(GoogleAuthRequest request, CancellationToken cancellation) => throw new NotSupportedException();
        public Task<Response<TokenResponse>> GetCurrentTokenAsync(CancellationToken cancellation) => throw new NotSupportedException();
        public Task LogoutAsync(CancellationToken cancellation, string? expectedLogin = null) => throw new NotSupportedException();
    }

    private sealed class TokenStorage(TokenResponse tokens) : IAuthStorageService
    {
        public TokenResponse Tokens { get; private set; } = tokens;

        public ValueTask CacheAuthTokens(TokenResponse tokenResponse)
        {
            Tokens = tokenResponse;
            return ValueTask.CompletedTask;
        }

        public ValueTask<string?> GetCachedAuthTokenAsync() => ValueTask.FromResult<string?>(Tokens.Token);
        public ValueTask<string?> GetCachedRefreshTokenAsync() => ValueTask.FromResult<string?>(Tokens.RefreshToken);
        public ValueTask<ICollection<string>?> GetCachedPermissionsAsync() => ValueTask.FromResult<ICollection<string>?>(Tokens.Permissions);
        public ValueTask<DateTime> GetAuthTokenExpiryDate() => ValueTask.FromResult(Tokens.TokenExpiryTime);
        public ValueTask<DateTime> GetRefreshTokenExpiryDate() => ValueTask.FromResult(Tokens.RefreshTokenExpiryTime);
        public Task ClearCacheAsync() => throw new NotSupportedException();
    }
}
