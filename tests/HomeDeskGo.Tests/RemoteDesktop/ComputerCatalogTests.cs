using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HomeDeskGo.Backend.Features.RemoteDesktop;
using HomeDeskGo.Backend.Features.Roles.Common;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Tests.Users;
using HomeDeskGo.UI.Web.Client.Infrastructure.Services;
using HomeDeskGo.UI.Web.Components.Pages;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HomeDeskGo.Tests.RemoteDesktop;

public sealed class ComputerCatalogTests
{
    private const string Permission = "Permissions.RemoteDesktop.Connect";

    [Fact]
    public void DesktopPageAndMenuUseTheRootOnlyDesktopPermission()
    {
        Assert.Contains(PermissionCatalog.Root, item => item.Name == Permission);
        Assert.DoesNotContain(PermissionCatalog.Basic, item => item.Name == Permission);
        Assert.Equal(Permission, Assert.Single(typeof(Desktop).GetCustomAttributes<AuthorizeAttribute>()).Policy);
        var computers = Assert.Single(new MenuService().Menus, menu => menu.Path == "/");
        Assert.False(MenuService.IsVisible(computers, []));
        Assert.True(MenuService.IsVisible(computers, [Permission]));
    }

    [Fact]
    public void EmptyArrayHasNoDefaultDestination()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("""{"Rdp":{"Computers":[]}}"""));
        var catalog = Resolve(new ConfigurationBuilder().AddJsonStream(input).Build());

        Assert.Empty(catalog.Computers);
        Assert.Null(catalog.Find("desktop"));
    }

    [Fact]
    public void JsonBindsTwoTargetsAndExposesOnlyPickerMetadata()
    {
        const string json = """
            { "Rdp": { "Computers": [
              { "Id": "desk", "Name": "Desk", "Host": "office.example.test", "Port": 3389, "UserName": "operator" },
              { "Id": "laptop", "Name": "Laptop", "Host": "10.0.0.4", "Port": 3390 }
            ] } }
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var catalog = Resolve(new ConfigurationBuilder().AddJsonStream(input).Build());

        Assert.Equal("office.example.test", catalog.Find("desk")?.Host);
        Assert.Equal(3390, catalog.Find("laptop")?.Port);
        Assert.Null(catalog.Find("desk/other"));
        Assert.DoesNotContain("operator", JsonSerializer.Serialize(catalog.Computers));
    }

    [Fact]
    public void IndexedEnvironmentVariablesBindSeparateTargets()
    {
        string prefix = $"CATALOG_{Guid.NewGuid():N}_";
        Dictionary<string, string?> values = TwoComputers();
        try
        {
            foreach ((string key, string? value) in values)
                Environment.SetEnvironmentVariable(prefix + key.Replace(":", "__"), value);

            var catalog = Resolve(new ConfigurationBuilder().AddEnvironmentVariables(prefix).Build());
            Assert.Equal(2, catalog.Computers.Count);
            Assert.Equal(3389, catalog.Find("desk")?.Port);
            Assert.Equal(3390, catalog.Find("laptop")?.Port);
        }
        finally
        {
            foreach (string key in values.Keys)
                Environment.SetEnvironmentVariable(prefix + key.Replace(":", "__"), null);
        }
    }

    [Theory]
    [InlineData("Id", "")]
    [InlineData("Id", "DESK")]
    [InlineData("Id", "../bad")]
    [InlineData("Name", " ")]
    [InlineData("Host", "")]
    [InlineData("Host", "https://example.test/rdp")]
    [InlineData("Host", "192.0.2.55")]
    [InlineData("Host", "169.254.169.254")]
    [InlineData("Port", null)]
    [InlineData("Port", "0")]
    [InlineData("Port", "65536")]
    [InlineData("Port", "wrong")]
    [InlineData("Password", "disallowed")]
    public void InvalidConfigurationStopsRegistration(string field, string? value)
    {
        Dictionary<string, string?> data = TwoComputers();
        data[$"Rdp:Computers:1:{field}"] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(data).Build();

        var error = Assert.Throws<InvalidOperationException>(() => Resolve(configuration));

        Assert.Contains("Rdp:Computers:1", error.Message);
        Assert.DoesNotContain("disallowed", error.ToString());
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.0.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("100.128.0.1", false)]
    [InlineData("::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("::ffff:192.168.1.1", true)]
    [InlineData("::ffff:192.0.2.1", false)]
    [InlineData("2001:db8::1", false)]
    public void DestinationMustStayOnPrivateOrLoopbackNetworks(string address, bool expected)
    {
        Assert.Equal(expected, RdpComputer.IsPrivateAddress(IPAddress.Parse(address)));
    }

    [Fact]
    public async Task PickerRequiresLiveRolePermissionAndNeverReturnsDestinations()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        DomainTestServices.Register(builder.Services, SeedDataConstants.RootTenant.Id);
        builder.Services.AddComputerCatalog(new ConfigurationBuilder().AddInMemoryCollection(TwoComputers()).Build());
        builder.Services.AddScoped<GetComputers.Handler>();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        await using WebApplication app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await DomainTestServices.AddUserAsync(scope.ServiceProvider, "member@example.test");
        var role = await DomainTestServices.AddRoleAsync(scope.ServiceProvider, "Remote operators");
        db.UserRoles.Add(new ApplicationUserRole { UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();

        app.Urls.Add("http://127.0.0.1:0");
        new GetComputers.Route().MapRoute(app.MapGroup("/api"));
        // The same cookie advertises a stale display permission throughout the test.
        app.MapGet("/test-login", (HttpContext context) =>
            context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim(AppClaimTypes.Permission, Permission)], "test"))));
        await app.StartAsync();

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(Assert.Single(app.Urls))
        };
        using HttpResponseMessage denied = await client.GetAsync("/api/rdp/computers");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.DoesNotContain("Desk", await denied.Content.ReadAsStringAsync());

        using HttpResponseMessage login = await client.GetAsync("/test-login");
        login.EnsureSuccessStatusCode();
        await AssertForbiddenAsync();
        var grant = new ApplicationRoleClaim
        {
            RoleId = role.Id,
            ClaimType = AppClaimTypes.Permission,
            ClaimValue = Permission
        };
        db.RoleClaims.Add(grant);
        await db.SaveChangesAsync();

        using HttpResponseMessage allowed = await client.GetAsync("/api/rdp/computers");
        allowed.EnsureSuccessStatusCode();
        Assert.True(allowed.Headers.CacheControl?.NoStore);
        using JsonDocument json = JsonDocument.Parse(await allowed.Content.ReadAsStringAsync());
        JsonElement data = json.RootElement.GetProperty("data");
        Assert.Equal(2, data.GetArrayLength());
        Assert.Equal("Desk", data[0].GetProperty("name").GetString());
        Assert.Equal("laptop", data[1].GetProperty("id").GetString());
        foreach (JsonElement computer in data.EnumerateArray())
            Assert.All(computer.EnumerateObject(), property => Assert.Contains(property.Name, new[] { "id", "name" }));

        grant.IsDeleted = true;
        await db.SaveChangesAsync();
        await AssertForbiddenAsync();

        async Task AssertForbiddenAsync()
        {
            using HttpResponseMessage forbidden = await client.GetAsync("/api/rdp/computers");
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.DoesNotContain("Desk", await forbidden.Content.ReadAsStringAsync());
        }
    }

    private static ComputerCatalog Resolve(IConfiguration configuration)
    {
        using ServiceProvider services = new ServiceCollection().AddComputerCatalog(configuration).BuildServiceProvider();
        return services.GetRequiredService<ComputerCatalog>();
    }

    private static Dictionary<string, string?> TwoComputers() => new()
    {
        ["Rdp:Computers:0:Id"] = "desk",
        ["Rdp:Computers:0:Name"] = "Desk",
        ["Rdp:Computers:0:Host"] = "127.0.0.1",
        ["Rdp:Computers:0:Port"] = "3389",
        ["Rdp:Computers:0:UserName"] = "legacy-user",
        ["Rdp:Computers:1:Id"] = "laptop",
        ["Rdp:Computers:1:Name"] = "Laptop",
        ["Rdp:Computers:1:Host"] = "127.0.0.1",
        ["Rdp:Computers:1:Port"] = "3390"
    };
}
