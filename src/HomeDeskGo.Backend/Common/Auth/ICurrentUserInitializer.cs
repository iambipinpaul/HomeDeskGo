using System.Security.Claims;

namespace HomeDeskGo.Backend.Common.Auth;

public interface ICurrentUserInitializer
{
    public void SetCurrentUser(ClaimsPrincipal user);

    public void SetCurrentUserId(string userId);
}
