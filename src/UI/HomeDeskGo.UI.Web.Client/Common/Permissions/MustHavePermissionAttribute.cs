using Microsoft.AspNetCore.Authorization;

namespace HomeDeskGo.UI.Web.Client.Common.Permissions;

public class MustHavePermissionAttribute : AuthorizeAttribute
{
    public MustHavePermissionAttribute(string action, string resource)
    {
        Policy = UiPermissionPolicy.NameFor(action, resource);
    }
}
