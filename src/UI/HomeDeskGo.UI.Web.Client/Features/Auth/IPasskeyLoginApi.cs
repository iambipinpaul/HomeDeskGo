using HomeDeskGo.Contracts.Contracts.Auth;
using Refit;

namespace HomeDeskGo.UI.Web.Client.Features.Auth;

[Headers("X-Krafter-Mfa: 1")]
public interface IPasskeyLoginApi
{
    [Post("/api/passkeys/login-options")]
    Task<Response<PasskeyOptionsResponse>> LoginOptionsAsync(
        [Header("X-Krafter-Passkey-Browser")] string? browserProof = null, CancellationToken cancellationToken = default);

    [Post("/api/passkeys/login")]
    Task<Response<LoginResponse>> LoginAsync([Body] PasskeyLoginRequest request,
        [Header("X-Krafter-Passkey-Browser")] string? browserProof = null, CancellationToken cancellationToken = default);
}
