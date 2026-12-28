using System.Reflection;
using HomeDeskGo.Backend.Features.AppInfo;

namespace HomeDeskGo.Tests.Configuration;

public sealed class AppInfoTests
{
    [Fact]
    public void ReportsThePublishedVersionWithoutTreatingStartupAsBuildTime()
    {
        string version = typeof(GetAppInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        string? info = new GetAppInfo.Handler().GetAppInfo().Data;

        Assert.Contains($"version {version},", info);
        Assert.DoesNotContain("built on", info);
    }
}
