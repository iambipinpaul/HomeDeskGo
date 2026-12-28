using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Features.Auth.Common;

public sealed partial class TwoFactorService
{
    private const string InvalidSetup = "Setup expired or unavailable. Sign in again.";

    private async Task<Response<LoginResponse>> StartInitialEnrollmentAsync(ApplicationUser user, string method,
        DateTimeOffset primaryTime, CancellationToken cancellationToken)
    {
        if (!protectionOptions.Value.EnrollmentAllowed)
        {
            return Response<LoginResponse>.CustomError("Authenticator setup is unavailable until secure key storage is configured.", 503);
        }

        var proof = await InitialProofAsync(user, method);
        if (proof is null)
        {
            return Response<LoginResponse>.Unauthorized("Sign in with Google or reset your password to set up an authenticator.");
        }

        // Only the most recent primary sign-in can set up this account, including a pending QR code.
        foreach (var previous in await db.TwoFactorChallenges.Where(x => x.UserId == user.Id &&
            (x.Purpose == TwoFactorChallenge.FirstSetup || x.Purpose == TwoFactorChallenge.FirstConfirm))
            .ToListAsync(cancellationToken))
        {
            previous.IsDeleted = true;
            previous.ProtectedKey = null;
        }

        var (id, challenge) = NewChallenge(user, TwoFactorChallenge.FirstSetup, primaryTime + LoginChallengeLifetime);
        challenge.PrimaryMethod = method;
        challenge.ProtectedKey = GoogleEmailHash(user);
        await db.SaveChangesAsync(cancellationToken);
        return Response<LoginResponse>.Success(new(null, new(id, challenge.ExpiresAt) { Enrollment = proof }));
    }

    // A recent password check already supplies the setup proof. Other sign-ins must supply
    // the account password or verify a code delivered to the Google-verified address.
    private async Task<InitialEnrollmentProof?> InitialProofAsync(ApplicationUser user, string? method)
    {
        if (await users.HasPasswordAsync(user))
        {
            return method == "pwd" ? InitialEnrollmentProof.PrimaryVerified : InitialEnrollmentProof.Password;
        }

        return method == "google" ? InitialEnrollmentProof.Email : null;
    }

    internal Task<Response<EnrollmentEmail>> PrepareInitialEmailAsync(InitialEnrollmentRequest request,
        CancellationToken cancellationToken) =>
        WithInitialChallengeAsync<EnrollmentEmail>(request.ChallengeId, TwoFactorChallenge.FirstSetup, async (user, challenge) =>
        {
            if (await InitialProofAsync(user, challenge.PrimaryMethod) != InitialEnrollmentProof.Email)
            {
                return Response<EnrollmentEmail>.Unauthorized(InvalidSetup);
            }
            return await CreateEnrollmentEmailAsync(user, challenge.Id, challenge.ExpiresAt, cancellationToken);
        }, cancellationToken);

    internal Task<Response<TwoFactorSetupResponse>> BeginInitialEnrollmentAsync(InitialEnrollmentRequest request,
        CancellationToken cancellationToken) =>
        WithInitialChallengeAsync<TwoFactorSetupResponse>(request.ChallengeId, TwoFactorChallenge.FirstSetup, async (user, challenge) =>
        {
            var proof = request.Proof;
            switch (await InitialProofAsync(user, challenge.PrimaryMethod))
            {
                case InitialEnrollmentProof.PrimaryVerified:
                    break;
                case InitialEnrollmentProof.Password:
                    if (string.IsNullOrWhiteSpace(proof?.Password) || !await users.CheckPasswordAsync(user, proof.Password))
                    {
                        if (await RecordChallengeFailureAsync(user, challenge, cancellationToken))
                            return Response<TwoFactorSetupResponse>.Unauthorized(InvalidSetup);
                        return Response<TwoFactorSetupResponse>.BadRequest("Verify your account password.");
                    }
                    break;
                case InitialEnrollmentProof.Email:
                    if (proof is null || !await ConsumeEnrollmentEmailAsync(user, proof, challenge.Id, cancellationToken))
                        return Response<TwoFactorSetupResponse>.BadRequest("Verify the code sent to your email.");
                    break;
                default:
                    return Response<TwoFactorSetupResponse>.Unauthorized(InvalidSetup);
            }

            challenge.IsDeleted = true;
            challenge.ProtectedKey = null;
            return await CreateSetupAsync(user, TwoFactorChallenge.FirstConfirm, challenge.ExpiresAt, cancellationToken);
        }, cancellationToken);

    internal Task<Response<RecoveryCodesResponse>> ConfirmInitialEnrollmentAsync(TwoFactorRequest request,
        CancellationToken cancellationToken) =>
        WithInitialChallengeAsync<RecoveryCodesResponse>(request.ChallengeId, TwoFactorChallenge.FirstConfirm,
            (user, challenge) => ActivateAuthenticatorAsync(user, challenge, request, cancellationToken), cancellationToken);

    private async Task<Response<T>> WithInitialChallengeAsync<T>(string id, string purpose,
        Func<ApplicationUser, TwoFactorChallenge, Task<Response<T>>> action, CancellationToken cancellationToken)
    {
        string hash = Hash(id);
        string? userId = await db.TwoFactorChallenges.Where(x => x.Id == hash && x.Purpose == purpose)
            .Select(x => x.UserId).SingleOrDefaultAsync(cancellationToken);
        if (userId is null) return Response<T>.Unauthorized(InvalidSetup);

        return await LockedAsync(userId, async () =>
        {
            ApplicationUser? user = await users.FindByIdAsync(userId);
            var challenge = await ValidChallengeAsync(hash, user, purpose, cancellationToken);
            if (user is null || user.TwoFactorEnabled || challenge is null || !await EligibleAsync(user, cancellationToken) ||
                (purpose == TwoFactorChallenge.FirstSetup && challenge.ProtectedKey != GoogleEmailHash(user)))
            {
                return Response<T>.Unauthorized(InvalidSetup);
            }
            if (!protectionOptions.Value.EnrollmentAllowed)
            {
                return Response<T>.CustomError("Authenticator setup is unavailable until secure key storage is configured.", 503);
            }
            return await action(user, challenge);
        }, cancellationToken, Response<T>.CustomError);
    }
}
