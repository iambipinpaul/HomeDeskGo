using System.Net;
using System.Net.Http.Json;
using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Features.Auth;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Features.Roles.Common;
using HomeDeskGo.Backend.Features.Tenants.Common;
using HomeDeskGo.Backend.Features.Users;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Enums;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;
using HomeDeskGo.Contracts.Contracts.Roles;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeDeskGo.Tests.Auth;

[Collection("MFA PostgreSQL")]
public sealed class GoogleAccountLoginTests
{
    private const string Email = "google-login@example.test";

    [Fact]
    public async Task UnknownVerifiedEmailCannotSignUpEvenWhenBasicRoleExistsAsync()
    {
        using var harness = new MfaHarness();
        using MfaScope setup = harness.Scope();
        await AddBasicRoleAsync(setup);

        await AssertRejectedCallbackAsync(harness, "test");

        using MfaScope check = harness.Scope();
        Assert.Empty(await check.Db.Users.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await check.Db.UserRoles.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await check.Db.UserRefreshTokens.ToListAsync());
        Assert.Empty(await check.Db.TwoFactorChallenges.ToListAsync());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task InactiveAccountOrUnverifiedEmailCannotStartLoginAsync(bool active, bool verified)
    {
        using var harness = new MfaHarness();
        using MfaScope setup = harness.Scope();
        var user = new ApplicationUser { Id = Guid.NewGuid().ToString(), Email = Email, UserName = Email, IsActive = active };
        Assert.True((await setup.Users.CreateAsync(user)).Succeeded);

        await AssertRejectedCallbackAsync(harness, "test", verified);

        Assert.Empty(await setup.Db.UserRefreshTokens.ToListAsync());
        Assert.Empty(await setup.Db.TwoFactorChallenges.ToListAsync());
    }

    [PostgresMfaFact]
    public Task DeletedEmailCannotBeRecreatedAndFailureReturnsToTheVerifiedTenantAsync() =>
        VerifyDeletedIdentifierAsync(reserveUsernameOnly: false);

    [PostgresMfaFact]
    public Task DeletedUsernameCannotBeRecreatedAndFailureReturnsToTheVerifiedTenantAsync() =>
        VerifyDeletedIdentifierAsync(reserveUsernameOnly: true);

    private static async Task VerifyDeletedIdentifierAsync(bool reserveUsernameOnly)
    {
        using var harness = new MfaHarness(Environment.GetEnvironmentVariable("KRAFTER_TEST_POSTGRES")!);
        string tenantId = Guid.NewGuid().ToString();
        using MfaScope setup = harness.Scope(tenantId);
        await setup.Db.Database.MigrateAsync();
        ApplicationRole basic = await AddBasicRoleAsync(setup);
        var deleted = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            IsActive = true,
            EmailConfirmed = true,
            Email = reserveUsernameOnly ? "retained@example.test" : Email.ToUpperInvariant(),
            UserName = Email.ToUpperInvariant()
        };
        Assert.True((await setup.Users.CreateAsync(deleted)).Succeeded);
        setup.Db.UserRoles.Add(new ApplicationUserRole { UserId = deleted.Id, RoleId = basic.Id });
        await setup.Db.SaveChangesAsync();
        Assert.False((await new DeleteUser.Handler(setup.Users, setup.Db).DeleteAsync(deleted.Id)).IsError);
        int deletedVersion = deleted.AuthenticationVersion;

        await AssertRejectedCallbackAsync(harness, tenantId);

        using MfaScope check = harness.Scope(tenantId);
        ApplicationUser retained = Assert.Single(await check.Db.Users.IgnoreQueryFilters()
            .Where(user => user.TenantId == tenantId).ToListAsync());
        Assert.Equal(deleted.Id, retained.Id);
        Assert.True(retained.IsDeleted);
        Assert.Equal(deletedVersion, retained.AuthenticationVersion);
        Assert.Empty(await check.Db.Users.ToListAsync());
        Assert.Empty(await check.Db.UserRoles.ToListAsync());
        Assert.Equal(0, await check.Db.UserRefreshTokens.CountAsync(token => token.UserId == deleted.Id));
    }

    private static async Task AssertRejectedCallbackAsync(MfaHarness harness, string tenantId, bool verified = true)
    {
        using MfaScope operation = harness.Scope(tenantId);
        using var client = new HttpClient(new GoogleTransport(verified));
        var authenticator = new CallbackAuthenticator(Handler(operation, client));
        var state = new GoogleLoginState(tenantId, "blue", "https://blue.example.test",
            "/users?filter=active#details", new string('A', 64), new string('v', 43));
        var flow = new GoogleOAuthFlow(new AuthorizationState(state), new Registry(tenantId), authenticator,
            new AppUrls { RootUiUrl = "https://app.example.test", TenantBaseDomain = "example.test" },
            Configuration(), harness.Clock, TenancyMode.Multi);

        Response<GoogleLoginCallbackResponse> callback = await flow.CallbackAsync(new()
        { State = new string('B', 64), RootCorrelation = new string('C', 64), Code = "provider-code" }, default);

        Assert.False(callback.IsError);
        Uri destination = new(callback.Data!.CompletionUrl);
        Assert.Equal("https://blue.example.test", destination.GetLeftPart(UriPartial.Authority));
        Assert.Equal("/login", destination.AbsolutePath);
        Assert.Empty(destination.Fragment);
        var query = QueryHelpers.ParseQuery(destination.Query);
        Assert.Equal("google-auth-failed", query["error"]);
        Assert.Equal(state.ReturnUrl, query["ReturnUrl"]);
        Assert.Equal(401, authenticator.Result!.StatusCode);
        Assert.Null(authenticator.Result.Data);
        Assert.Null(operation.Db.Database.CurrentTransaction);
        Assert.False(operation.Db.ChangeTracker.HasChanges());
        // A caller's later save must not insert a rejected tracked account.
        await operation.Db.SaveChangesAsync();
    }

    [PostgresMfaFact]
    public async Task ConcurrentGoogleCallbacksForUnknownEmailCannotCreateAnAccountAsync()
    {
        using var harness = new MfaHarness(Environment.GetEnvironmentVariable("KRAFTER_TEST_POSTGRES")!);
        string tenantId = Guid.NewGuid().ToString();
        using MfaScope setup = harness.Scope(tenantId);
        await setup.Db.Database.MigrateAsync();
        await AddBasicRoleAsync(setup);

        await Task.WhenAll(AssertRejectedCallbackAsync(harness, tenantId), AssertRejectedCallbackAsync(harness, tenantId));

        using MfaScope check = harness.Scope(tenantId);
        Assert.Empty(await check.Db.Users.IgnoreQueryFilters().Where(user => user.TenantId == tenantId).ToListAsync());
        Assert.Empty(await check.Db.UserRoles.ToListAsync());
        Assert.Empty(await check.Db.TwoFactorChallenges.ToListAsync());
    }

    [Fact]
    public async Task CallbackRetainsCurrentRefreshCredentialUntilRedemptionAsync()
    {
        using var harness = new MfaHarness();
        using MfaScope account = harness.Scope();
        var user = new ApplicationUser { Id = Guid.NewGuid().ToString(), Email = Email, UserName = Email, IsActive = true };
        Assert.True((await account.Users.CreateAsync(user, MfaHarness.Password)).Succeeded);
        var signedIn = await account.Mfa.PasswordLoginAsync(new() { Email = Email, Password = MfaHarness.Password }, "test");
        string current = signedIn.Data!.Tokens!.RefreshToken;
        using var client = new HttpClient(new GoogleTransport());
        using MfaScope callback = harness.Scope();
        var proof = await Handler(callback, client).VerifyCodeAsync("code", new string('v', 43), default);

        Assert.Equal(user.Id, proof.Data!.UserId);
        Assert.Equal(current, (await callback.Db.UserRefreshTokens.AsNoTracking().SingleAsync()).RefreshToken);
        using MfaScope redemption = harness.Scope();
        var result = await Handler(redemption, client).RedeemAsync(proof.Data, default);
        Assert.True(result.Data!.IsCompleted);
        Assert.NotEqual(current, result.Data.Tokens!.RefreshToken);
        Assert.Equal(result.Data.Tokens.RefreshToken,
            (await redemption.Db.UserRefreshTokens.AsNoTracking().SingleAsync()).RefreshToken);
        Assert.Empty(await redemption.Db.UserRoles.ToListAsync());
    }

    [Fact]
    public async Task ExistingEnrolledAccountRequiresMfaBeforeIssuingTokensAsync()
    {
        using var harness = new MfaHarness();
        using MfaScope setup = harness.Scope();
        var user = new ApplicationUser { Id = Guid.NewGuid().ToString(), Email = Email.ToUpperInvariant(), UserName = Email, IsActive = true };
        Assert.True((await setup.Users.CreateAsync(user, MfaHarness.Password)).Succeeded);
        (string secret, _) = await harness.EnrollAsync(setup, user);
        using var client = new HttpClient(new GoogleTransport());
        using MfaScope callback = harness.Scope();
        var proof = await Handler(callback, client).VerifyCodeAsync("code", new string('v', 43), default);
        Assert.Equal(user.Id, proof.Data!.UserId);

        using MfaScope redemption = harness.Scope();
        var login = await Handler(redemption, client).RedeemAsync(proof.Data, default);
        Assert.True(login.Data!.RequiresTwoFactor);
        Assert.Empty(await redemption.Db.UserRefreshTokens.ToListAsync());

        harness.Clock.Advance(TimeSpan.FromSeconds(30));
        var completed = await redemption.Mfa.CompleteLoginAsync(
            new() { ChallengeId = login.Data.Challenge!.Id, Code = harness.Code(secret) }, "test");
        Assert.False(completed.IsError);
        Assert.True(await redemption.Sessions.ValidateAsync(MfaHarness.Principal(completed.Data!)));
        Assert.Equal(user.Id, (await redemption.Db.UserRefreshTokens.SingleAsync()).UserId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExistingAccountHandoffCannotFollowReassignedEmailOrSurviveRevocationAsync(bool transferEmail)
    {
        using var harness = new MfaHarness();
        using MfaScope account = harness.Scope();
        var user = new ApplicationUser { Id = Guid.NewGuid().ToString(), Email = Email, UserName = Email, IsActive = true };
        Assert.True((await account.Users.CreateAsync(user)).Succeeded);
        using var client = new HttpClient(new GoogleTransport());
        using MfaScope callback = harness.Scope();
        var proof = await Handler(callback, client).VerifyCodeAsync("code", new string('v', 43), default);
        if (transferEmail)
        {
            user.Email = user.UserName = "new-address@example.test";
            Assert.True((await account.Users.UpdateAsync(user)).Succeeded);
            var replacement = new ApplicationUser { Id = Guid.NewGuid().ToString(), Email = Email, UserName = Email, IsActive = true };
            Assert.True((await account.Users.CreateAsync(replacement)).Succeeded);
        }
        else
        {
            user.AuthenticationVersion++;
            Assert.True((await account.Users.UpdateAsync(user)).Succeeded);
        }
        using MfaScope redemption = harness.Scope();
        var result = await Handler(redemption, client).RedeemAsync(proof.Data!, default);
        Assert.Equal(401, result.StatusCode);
        Assert.Empty(await redemption.Db.UserRefreshTokens.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyHandoffWithoutAccountIdCannotCreateOrClaimAnAccountAsync(bool createdSinceCallback)
    {
        using var harness = new MfaHarness();
        using MfaScope account = harness.Scope();
        await AddBasicRoleAsync(account);
        // Older callbacks issued a handoff with no user ID when the email was unclaimed.
        var proof = new GoogleAccountProof(Email, harness.Clock.GetUtcNow().ToUnixTimeSeconds(), null!, 0);
        if (createdSinceCallback)
        {
            var created = new ApplicationUser { Id = Guid.NewGuid().ToString(), Email = Email, UserName = Email, IsActive = true };
            Assert.True((await account.Users.CreateAsync(created)).Succeeded);
        }

        using var client = new HttpClient(new GoogleTransport());
        using MfaScope redemption = harness.Scope();
        var result = await Handler(redemption, client).RedeemAsync(proof, default);
        Assert.Equal(401, result.StatusCode);
        Assert.Null(result.Data);
        Assert.Equal(createdSinceCallback ? 1 : 0, await redemption.Db.Users.IgnoreQueryFilters().CountAsync());
        Assert.Empty(await redemption.Db.UserRoles.ToListAsync());
        Assert.Empty(await redemption.Db.TwoFactorChallenges.ToListAsync());
        Assert.Empty(await redemption.Db.UserRefreshTokens.ToListAsync());
    }

    private static async Task<ApplicationRole> AddBasicRoleAsync(MfaScope scope)
    {
        var role = new ApplicationRole { Id = Guid.NewGuid().ToString(), Name = RoleConstants.Basic };
        Assert.True((await scope.Services.GetRequiredService<RoleManager<ApplicationRole>>().CreateAsync(role)).Succeeded);
        return role;
    }

    private static ExternalAuth.Handler Handler(MfaScope scope, HttpClient client) => new(scope.Mfa, scope.Users,
        new ExternalAuth.GoogleAuthClient(client,
            Configuration(), NullLogger<ExternalAuth.GoogleAuthClient>.Instance), scope.Services.GetRequiredService<TimeProvider>());

    private static IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Urls:RootUiUrl"] = "https://app.example.test",
        ["Authentication:Google:ClientId"] = "synthetic-client",
        ["Authentication:Google:ClientSecret"] = "synthetic-secret"
    }).Build();

    private sealed class GoogleTransport(bool verified = true) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = request.RequestUri!.Host == "oauth2.googleapis.com"
                    ? JsonContent.Create(new { access_token = "synthetic-access-token" })
                    : JsonContent.Create(new { email = Email, verified_email = verified })
            });
    }

    private sealed class CallbackAuthenticator(ExternalAuth.Handler handler) : IGoogleAccountAuthenticator
    {
        public Response<GoogleAccountProof>? Result { get; private set; }
        public async Task<Response<GoogleAccountProof>> VerifyAsync(GoogleLoginState state, string code, CancellationToken cancellationToken)
        {
            Result = await handler.VerifyCodeAsync(code, state.CodeVerifier, cancellationToken);
            return Result;
        }

        public Task<Response<LoginResponse>> RedeemAsync(GoogleHandoff handoff, CancellationToken cancellationToken) =>
            handler.RedeemAsync(handoff.Account, cancellationToken);
    }

    private sealed class Registry(string tenantId) : ITenantFinderService
    {
        public Task<Response<Tenant>> Find(string? identifier, CancellationToken cancellationToken = default) =>
            Task.FromResult(Response<Tenant>.Success(new()
            { Id = tenantId, Identifier = "blue", IsActive = true, ValidUpto = DateTime.MaxValue }));
    }

    private sealed class AuthorizationState(GoogleLoginState state) : IAuthTransactionStore
    {
        public Task<string> CreateAsync<T>(string purpose, string tenantId, string proofHash, T payload,
            DateTimeOffset expiresAt, CancellationToken cancellationToken, System.Data.Common.DbTransaction? transaction = null) =>
            throw new InvalidOperationException("A rejected account must not produce a credential handoff.");

        public Task<T?> TakeAsync<T>(string id, string purpose, string proof, string? tenantId,
            CancellationToken cancellationToken) where T : class => Task.FromResult(state as T);
    }
}
