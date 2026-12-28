using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Tests.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace HomeDeskGo.Tests.Configuration;

public sealed class LocalPortalSetupTests : IDisposable
{
    private readonly DirectoryInfo state = Directory.CreateTempSubdirectory("homedeskgo-portal-");

    [Fact]
    public void RestartPreservesCredentialsAndKeepsInternalHttpOnLoopback()
    {
        IConfiguration first = Configure();
        AppUrls urls = UiUrlConfiguration.Resolve(first, BlazorHostingMode.SingleHost);
        Assert.Equal("https://+:8443;http://127.0.0.1:8080", first["urls"]);
        Assert.Equal(new Uri("https://localhost:8443"), urls.GetRootUiUri());
        Assert.Equal(new Uri("http://127.0.0.1:8080"), urls.GetServerApiUri());
        Assert.Equal("", urls.TenantBaseDomain);

        string certificatePath = first["Kestrel:Certificates:Default:Path"]!;
        string keyPath = first["Kestrel:Certificates:Default:KeyPath"]!;
        Assert.Equal(Path.Combine(state.FullName, "localhost.crt"), certificatePath);
        Assert.DoesNotContain("PRIVATE KEY", File.ReadAllText(certificatePath));
        Assert.False(File.Exists(Path.Combine(state.FullName, "ca-bundle.crt")));
        using X509Certificate2 https = X509Certificate2.CreateFromPemFile(certificatePath, keyPath);
        Assert.True(https.MatchesHostname("localhost", allowCommonName: false));
        Assert.True(https.MatchesHostname("127.0.0.1"));
        Assert.True(https.HasPrivateKey);

        string mfaPath = first["TwoFactor:KeyEncryptionCertificatePath"]!;
        string password = first["TwoFactor:KeyEncryptionCertificatePassword"]!;
        using X509Certificate2 mfa = X509CertificateLoader.LoadPkcs12FromFile(mfaPath, password);
        Assert.True(mfa.HasPrivateKey);
        Assert.True(mfa.NotAfter > https.NotAfter);
        Assert.Equal("operator", first["TickerQBasicAuth:Username"]);
        Assert.Equal(96, first["SecuritySettings:JwtSettings:Key"]!.Length);
        Assert.Equal(64, first["TickerQBasicAuth:Password"]!.Length);
        Assert.NotEqual(password, first["TickerQBasicAuth:Password"]);

        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Assert.Equal(owner, File.GetUnixFileMode(state.FullName));
            Assert.Equal(owner, File.GetUnixFileMode(first["TwoFactor:KeyRingPath"]!));
            Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(mfaPath));
            Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(keyPath));
        }

        IConfiguration restart = Configure();
        Assert.Equal(first["SecuritySettings:JwtSettings:Key"], restart["SecuritySettings:JwtSettings:Key"]);
        Assert.Equal(first["TickerQBasicAuth:Password"], restart["TickerQBasicAuth:Password"]);
        Assert.Equal(password, restart["TwoFactor:KeyEncryptionCertificatePassword"]);
        using X509Certificate2 restored = X509CertificateLoader.LoadPkcs12FromFile(mfaPath, password);
        Assert.Equal(mfa.Thumbprint, restored.Thumbprint);
        using X509Certificate2 current = X509CertificateLoader.LoadCertificateFromFile(certificatePath);
        Assert.Equal(https.Thumbprint, current.Thumbprint);
    }

    [Fact]
    public void ProxyHandlesHttpsWhileMfaKeysSurviveRestart()
    {
        var config = new ConfigurationManager
        {
            ["Urls:RootUiUrl"] = "https://desk.example.test/",
            ["ReverseProxy:KnownProxies:0"] = "192.0.2.10"
        };
        LocalPortalSetup.Configure(config, state.FullName);
        Assert.Equal("http://+:8080", config["urls"]);
        Assert.Equal("https://desk.example.test", config["Urls:RootUiUrl"]);
        Assert.Equal("http://127.0.0.1:8080", config["Urls:ServerApiBaseUrl"]);
        Assert.Null(config["Kestrel:Certificates:Default:Path"]);
        Assert.Empty(state.GetFiles("localhost.*"));
        Assert.Empty(state.GetFiles("ca-bundle.crt"));

        string mfa = config["TwoFactor:KeyEncryptionCertificatePath"]!;
        byte[] original = File.ReadAllBytes(mfa);
        LocalPortalSetup.Configure(config, state.FullName);
        Assert.Equal(original, File.ReadAllBytes(mfa));
        Assert.Equal(original, File.ReadAllBytes(Configure()["TwoFactor:KeyEncryptionCertificatePath"]!));
    }

    [Theory]
    [InlineData("http://desk.example.test", "HTTPS")]
    [InlineData("https://desk.example.test", "trusted reverse proxy")]
    public void InvalidProxySettingsFailBeforeWritingKeys(string origin, string error)
    {
        var config = new ConfigurationManager { ["Urls:RootUiUrl"] = origin };
        var failure = Assert.Throws<InvalidOperationException>(() => LocalPortalSetup.Configure(config, state.FullName));
        Assert.Contains(error, failure.Message);
        Assert.Empty(state.GetFileSystemInfos());
    }

    [Theory]
    [InlineData("https", "192.0.2.1", 204)]
    [InlineData("http", "127.0.0.1", 204)]
    [InlineData("http", "::1", 204)]
    [InlineData("http", "192.0.2.1", 403)]
    public async Task OnlyLoopbackListenersAllowPlainHttp(string scheme, string listener, int status)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Connection.LocalIpAddress = IPAddress.Parse(listener);
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers["X-Forwarded-Proto"] = "https";

        await LocalPortalSetup.RequireHttpsOrLoopback(context, ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });

        Assert.Equal(status, context.Response.StatusCode);
    }

    [Fact]
    public void RenewsExpiringHttpsCertificateIndependentlyOfMfa()
    {
        IConfiguration configuration = Configure();
        string path = configuration["Kestrel:Certificates:Default:Path"]!;
        string mfa = configuration["TwoFactor:KeyEncryptionCertificatePath"]!;
        byte[] original = File.ReadAllBytes(mfa);
        using RSA rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(configuration["Kestrel:Certificates:Default:KeyPath"]!));
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 expiring = request.CreateSelfSigned(now.AddDays(-1), now.AddHours(2));
        File.WriteAllText(path, expiring.ExportCertificatePem());
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead);

        Configure();

        using X509Certificate2 renewed = X509CertificateLoader.LoadCertificateFromFile(path);
        Assert.True(renewed.NotAfter.ToUniversalTime() > DateTime.UtcNow.AddDays(300));
        Assert.Equal(original, File.ReadAllBytes(mfa));
    }

    [Fact]
    public async Task FreshAndResetCredentialsDoNotRequireAnExistingKeyRingAsync()
    {
        using var harness = new MfaHarness();
        using MfaScope scope = harness.Scope();
        await LocalPortalSetup.CheckMfaKeyRingAsync(scope.Db, state.FullName, default);
        IConfiguration configuration = Configure();

        scope.Db.TwoFactorCredentials.AddRange(
            new TwoFactorCredential { UserId = "reset", ProtectedKey = null },
            new TwoFactorCredential { UserId = "deleted", ProtectedKey = "unused", IsDeleted = true });
        await scope.Db.SaveChangesAsync();

        await LocalPortalSetup.CheckMfaKeyRingAsync(scope.Db, state.FullName, default);
        Assert.Empty(Directory.GetFileSystemEntries(configuration["TwoFactor:KeyRingPath"]!));
    }

    [Fact]
    public async Task EnrollmentInAnotherTenantRequiresRestoreBeforeCreatingNewSecretsAsync()
    {
        using var harness = new MfaHarness();
        using MfaScope tenant = harness.Scope("another-tenant");
        await harness.EnrollAsync(tenant, await tenant.AddUserAsync());
        using MfaScope startup = harness.Scope();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalPortalSetup.CheckMfaKeyRingAsync(startup.Db, state.FullName, default));

        Assert.Contains("Restore", error.Message);
        Assert.Contains("backup", error.Message);
        Assert.Empty(state.GetFileSystemInfos());
    }

    [Fact]
    public async Task EnrolledPortalRequiresKeyFilesEvenWhenOriginalSecretsRemainAsync()
    {
        IConfiguration configuration = Configure();
        var ring = new DirectoryInfo(configuration["TwoFactor:KeyRingPath"]!);
        using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12FromFile(
            configuration["TwoFactor:KeyEncryptionCertificatePath"]!, configuration["TwoFactor:KeyEncryptionCertificatePassword"]);
        var protector = DataProtectionProvider.Create(ring, certificate).CreateProtector("test");
        using var harness = new MfaHarness();
        using MfaScope scope = harness.Scope();
        scope.Db.TwoFactorCredentials.Add(new TwoFactorCredential
        {
            UserId = "enrolled",
            ProtectedKey = protector.Protect("test-authenticator-secret")
        });
        await scope.Db.SaveChangesAsync();
        await LocalPortalSetup.CheckMfaKeyRingAsync(scope.Db, state.FullName, default);

        string key = Assert.Single(ring.GetFiles("key-*.xml")).FullName;
        string backup = Path.Combine(state.FullName, "backup.xml");
        File.Move(key, backup);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalPortalSetup.CheckMfaKeyRingAsync(scope.Db, state.FullName, default));
        Assert.Contains("MFA key ring", error.Message);
        Assert.Empty(ring.GetFileSystemInfos());

        File.WriteAllText(key, "");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalPortalSetup.CheckMfaKeyRingAsync(scope.Db, state.FullName, default));
        File.Move(backup, key, overwrite: true);
        await LocalPortalSetup.CheckMfaKeyRingAsync(scope.Db, state.FullName, default);
    }

    [Fact]
    public void ExistingKeyRingWithoutOriginalSecretsRequiresRestore()
    {
        string key = Path.Combine(state.CreateSubdirectory("keys").FullName, "key.xml");
        File.WriteAllText(key, "existing key");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Configure());

        Assert.Contains("Restore", error.Message);
        Assert.Empty(state.GetFiles());
        Assert.Equal("existing key", File.ReadAllText(key));
    }

    [Fact]
    public void PasswordReuseFailsBeforeWritingFiles()
    {
        var configuration = new ConfigurationManager { ["Bootstrap:RootPassword"] = "same", ["PGPASSWORD"] = "same" };
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            LocalPortalSetup.Configure(configuration, state.FullName));
        Assert.Contains("database password", error.Message);
        Assert.DoesNotContain("same", error.Message);
        Assert.Empty(state.GetFileSystemInfos());
    }

    private IConfiguration Configure()
    {
        var configuration = new ConfigurationManager { ["PGPASSWORD"] = "test-only", ["Urls:TenantBaseDomain"] = "example.com" };
        LocalPortalSetup.Configure(configuration, state.FullName);
        return configuration;
    }

    public void Dispose() => state.Delete(recursive: true);
}
