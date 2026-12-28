using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth.Common;

public interface ITokenService
{
    Task<TokenResponse> IssueAsync(ApplicationUser user, string ipAddress,
        TokenAuthentication authentication, CancellationToken cancellationToken = default);
}
