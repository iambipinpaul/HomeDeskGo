using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web.Configuration;
using HomeDeskGo.Contracts.Contracts.Auth;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Tests.Auth;

public sealed class InitialEnrollmentTests
{
    [Theory]
    [InlineData("pwd", InitialEnrollmentProof.PrimaryVerified)]
    [InlineData("google", InitialEnrollmentProof.Password)]
    [InlineData("passkey", InitialEnrollmentProof.Password)]
    public async Task FirstSignInOnlyAllowsEnrollmentAndEverySubsequentLoginRequiresACode(
        string method, InitialEnrollmentProof expectedProof)
    {
        Assert.True(new SecuritySettings().RequireTwoFactor);
        using var harness = new MfaHarness(requireTwoFactor: true);
        using var scope = harness.Scope();
        var user = await scope.AddUserAsync();

        async Task<LoginResponse> StartAsync() => (method switch
        {
            "pwd" => await scope.Mfa.PasswordLoginAsync(MfaHarness.PasswordRequest(), "test"),
            "google" => await scope.GoogleLoginAsync(user.Id),
            _ => await scope.Mfa.StartLoginAsync(user, "test", method, harness.Clock.GetUtcNow(), default)
        }).Data!;

        var primary = await StartAsync();
        Assert.Null(primary.Tokens);
        Assert.Equal(expectedProof, primary.Challenge?.Enrollment);
        var request = new InitialEnrollmentRequest { ChallengeId = primary.Challenge!.Id };
        Assert.Equal(401, (await scope.Mfa.CompleteLoginAsync(new() { ChallengeId = request.ChallengeId, Code = "123456" }, "test")).StatusCode);
        Assert.Equal(401, (await scope.Mfa.PrepareInitialEmailAsync(request, default)).StatusCode);
        if (expectedProof == InitialEnrollmentProof.Password)
        {
            Assert.Equal(400, (await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).StatusCode);
            request.Proof = new() { Password = MfaHarness.Password };
        }

        var setup = (await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).Data!;
        Assert.Equal(primary.Challenge.ExpiresAt, setup.ExpiresAt);
        Assert.Equal(401, (await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).StatusCode);
        Assert.Equal(400, (await scope.Mfa.ConfirmInitialEnrollmentAsync(new()
        { ChallengeId = setup.EnrollmentId, Code = "invalid" }, default)).StatusCode);
        Assert.False(user.TwoFactorEnabled);
        string firstCode = harness.Code(setup.SharedKey);
        var confirmation = new TwoFactorRequest { ChallengeId = setup.EnrollmentId, Code = firstCode };
        Assert.Equal(10, (await scope.Mfa.ConfirmInitialEnrollmentAsync(confirmation, default)).Data!.Codes.Count);
        Assert.Equal(401, (await scope.Mfa.ConfirmInitialEnrollmentAsync(confirmation, default)).StatusCode);
        Assert.Empty(await scope.Db.UserRefreshTokens.ToListAsync());

        var pending = await StartAsync();
        Assert.Null(pending.Tokens);
        Assert.Null(pending.Challenge!.Enrollment);
        Assert.Equal(401, (await scope.Mfa.BeginInitialEnrollmentAsync(new() { ChallengeId = pending.Challenge.Id }, default)).StatusCode);
        var login = new TwoFactorRequest { ChallengeId = pending.Challenge.Id, Code = firstCode };
        Assert.Equal(400, (await scope.Mfa.CompleteLoginAsync(login, "test")).StatusCode);
        harness.Clock.Advance(TimeSpan.FromSeconds(30));
        login.Code = harness.Code(setup.SharedKey);
        var completed = await scope.Mfa.CompleteLoginAsync(login, "test");
        var principal = MfaHarness.Principal(completed.Data!);
        Assert.True(await scope.Sessions.ValidateAsync(principal));
        Assert.Equal(403, (await scope.Mfa.DisableAsync(user.Id, new() { Code = login.Code }, principal)).StatusCode);
        Assert.True(user.TwoFactorEnabled);
    }

    [Fact]
    public async Task GoogleOnlySetupRequiresEmailProofFromTheCurrentSignIn()
    {
        using var harness = new MfaHarness(requireTwoFactor: true);
        using var scope = harness.Scope();
        var user = await scope.AddUserAsync();
        Assert.True((await scope.Users.RemovePasswordAsync(user)).Succeeded);
        var google = (await scope.GoogleLoginAsync(user.Id)).Data!;
        Assert.Equal(InitialEnrollmentProof.Email, google.Challenge?.Enrollment);
        var request = new InitialEnrollmentRequest { ChallengeId = google.Challenge!.Id };
        var delivery = (await scope.Mfa.PrepareInitialEmailAsync(request, default)).Data!;
        Assert.Equal(429, (await scope.Mfa.PrepareInitialEmailAsync(request, default)).StatusCode);
        Assert.Equal(400, (await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).StatusCode);
        request.Proof = new() { Code = delivery.Code, EnrollmentEmailId = delivery.Challenge.Id };
        var next = (await scope.GoogleLoginAsync(user.Id)).Data!.Challenge!;
        Assert.Equal(401, (await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).StatusCode);
        request.ChallengeId = next.Id;
        Assert.Equal(400, (await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).StatusCode);
        harness.Clock.Advance(TimeSpan.FromSeconds(61));
        var current = (await scope.Mfa.PrepareInitialEmailAsync(request, default)).Data!;
        request.Proof = new() { Code = current.Code, EnrollmentEmailId = current.Challenge.Id };
        Assert.NotNull((await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).Data);
        Assert.Equal(401, (await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).StatusCode);
        Assert.Empty(await scope.Db.UserRefreshTokens.ToListAsync());
    }

    [Fact]
    public async Task SetupIsTenantBoundAndExpiresWithPrimaryProofEvenAfterScanning()
    {
        using var harness = new MfaHarness(requireTwoFactor: true);
        using var scope = harness.Scope();
        using var other = harness.Scope("other");
        var user = await scope.AddUserAsync();
        var primary = await scope.Mfa.PasswordLoginAsync(MfaHarness.PasswordRequest(), "test");
        var request = new InitialEnrollmentRequest { ChallengeId = primary.Data!.Challenge!.Id };
        Assert.Equal(401, (await other.Mfa.BeginInitialEnrollmentAsync(request, default)).StatusCode);
        harness.Clock.Advance(TimeSpan.FromMinutes(4));
        var setup = (await scope.Mfa.BeginInitialEnrollmentAsync(request, default)).Data!;
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(401, (await scope.Mfa.ConfirmInitialEnrollmentAsync(new()
        { ChallengeId = setup.EnrollmentId, Code = harness.Code(setup.SharedKey) }, default)).StatusCode);
        Assert.False(user.TwoFactorEnabled);
        Assert.Empty(await scope.Db.TwoFactorCredentials.ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Tokens.IssueAsync(user, "test",
            new TokenAuthentication(harness.Clock.GetUtcNow().ToUnixTimeSeconds(), "pwd") { MfaVerified = true }));
    }

    [Fact]
    public async Task UnavailableKeyStorageDoesNotAllowPasswordOnlySignIn()
    {
        using var harness = new MfaHarness(enrollmentAllowed: false, requireTwoFactor: true);
        using var scope = harness.Scope();
        await scope.AddUserAsync();
        var response = await scope.Mfa.PasswordLoginAsync(MfaHarness.PasswordRequest(), "test");
        Assert.Equal(503, response.StatusCode);
        Assert.Null(response.Data);
        Assert.Empty(await scope.Db.UserRefreshTokens.ToListAsync());
    }
}
