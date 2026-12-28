using HomeDeskGo.Contracts.Contracts.Auth;
using Refit;

namespace HomeDeskGo.UI.Web.Client.Features.Auth;

[Headers("X-Krafter-Mfa: 1")]
public interface IInitialEnrollmentApi
{
    [Post("/api/two-factor/first-email")]
    Task<Response<TwoFactorChallengeResponse>> RequestEmailAsync([Body] InitialEnrollmentRequest request, CancellationToken cancellationToken = default);

    [Post("/api/two-factor/first-setup")]
    Task<Response<TwoFactorSetupResponse>> SetupAsync([Body] InitialEnrollmentRequest request, CancellationToken cancellationToken = default);

    [Post("/api/two-factor/first-confirm")]
    Task<Response<RecoveryCodesResponse>> ConfirmAsync([Body] TwoFactorRequest request, CancellationToken cancellationToken = default);
}
