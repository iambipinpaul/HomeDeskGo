using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.UI.Web.Client.Infrastructure.Auth;

public interface IAuthApiService
{
    Task<Response<TokenResponse>> CompleteTwoFactorAsync(TwoFactorRequest request, CancellationToken cancellation);

    public Task<Response<LoginResponse>> CreateTokenAsync(TokenRequest request, CancellationToken cancellation);

    public Task<Response<TokenResponse>> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellation);

    public Task<Response<LoginResponse>> ExternalAuthAsync(GoogleAuthRequest request, CancellationToken cancellation);

    public Task<Response<TokenResponse>> GetCurrentTokenAsync(CancellationToken cancellation);

    public Task LogoutAsync(CancellationToken cancellation, string? expectedLogin = null);
}
