using HomeDeskGo.Contracts.Common.Enums;

namespace HomeDeskGo.Contracts.Common;

public static class TenantSettings
{
    public const TenancyMode DefaultMode = TenancyMode.Single;
    public static readonly TenancyMode TenancyMode = DefaultMode;
}
