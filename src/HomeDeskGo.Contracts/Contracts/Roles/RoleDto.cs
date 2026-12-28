using HomeDeskGo.Contracts.Common.Models;

namespace HomeDeskGo.Contracts.Contracts.Roles;

public class RoleDto : CommonDtoProperty
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public List<string>? Permissions { get; set; } = [];
}
