using HomeDeskGo.Contracts.Common;

namespace HomeDeskGo.Backend.Features.Tenants.Common;

internal static class TenantLinkBuilder
{
    internal static string GetTenantLink(AppUrls urls, string? identifier) =>
        urls.GetTenantUiUri(identifier).GetLeftPart(UriPartial.Authority);
}
