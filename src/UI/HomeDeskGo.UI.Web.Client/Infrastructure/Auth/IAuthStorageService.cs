using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.UI.Web.Client.Infrastructure.Auth;

public interface IAuthStorageService
{
    public Task ClearCacheAsync();

    public ValueTask<DateTime> GetAuthTokenExpiryDate();

    public ValueTask<DateTime> GetRefreshTokenExpiryDate();

    public ValueTask CacheAuthTokens(TokenResponse tokenResponse);

    public ValueTask<string?> GetCachedAuthTokenAsync();

    public ValueTask<string?> GetCachedRefreshTokenAsync();

    public ValueTask<ICollection<string>?> GetCachedPermissionsAsync();
}
