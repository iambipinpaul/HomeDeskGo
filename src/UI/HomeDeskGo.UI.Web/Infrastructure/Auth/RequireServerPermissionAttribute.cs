using HomeDeskGo.Contracts.Common.Auth.Permissions;
using Microsoft.AspNetCore.Authorization;

namespace HomeDeskGo.UI.Web.Infrastructure.Auth;

// Static server pages can access resources directly. Use the backend's live permission check.
internal sealed class RequireServerPermissionAttribute : AuthorizeAttribute
{
    public RequireServerPermissionAttribute(string action, string resource)
    {
        Policy = PermissionDefinition.NameFor(action, resource);
    }
}
