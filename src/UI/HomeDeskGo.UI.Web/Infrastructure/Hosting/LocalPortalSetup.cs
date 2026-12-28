using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Contracts.Common;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.UI.Web.Infrastructure.Hosting;

internal static class LocalPortalSetup
{
    private static string KeyRingPath(string stateDirectory) => Path.Combine(stateDirectory, "keys");

    // Run before Configure can generate fresh secrets for a missing portal volume.
    internal static async Task CheckMfaKeyRingAsync(ApplicationDbContext db, string stateDirectory,
        CancellationToken cancellationToken)
    {
        var ring = new DirectoryInfo(KeyRingPath(stateDirectory));
        if (ring.Exists && ring.EnumerateFiles("key-*.xml").Any(file => file.Length > 0))
            return;

        // The same ring protects every tenant. A reset credential has no protected key.
        if (await db.TwoFactorCredentials.IgnoreQueryFilters()
            .AnyAsync(credential => !credential.IsDeleted && credential.ProtectedKey != null, cancellationToken))
        {
            throw new InvalidOperationException("The database has enrolled authenticators but the MFA key ring is missing or empty. " +
                "Restore the original portal secrets and MFA keys from a matching backup before restarting.");
        }
    }

    internal static void Configure(IConfiguration configuration, string stateDirectory)
    {
        if (configuration["Bootstrap:RootPassword"] is { Length: > 0 } ownerPassword &&
            ownerPassword == configuration["PGPASSWORD"])
            throw new InvalidOperationException("Choose different admin and database passwords.");

        const string localOrigin = "https://localhost:8443";
        const string internalApi = "http://127.0.0.1:8080";
        Uri origin = AppUrls.ParseOrigin(configuration["Urls:RootUiUrl"] ?? localOrigin, "Urls:RootUiUrl");
        bool local = origin == new Uri(localOrigin);
        if (origin.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Use an HTTPS address for the browser-facing portal.");
        if (!local && !configuration.GetSection("ReverseProxy:KnownProxies").Exists() &&
            !configuration.GetSection("ReverseProxy:KnownNetworks").Exists())
            throw new InvalidOperationException("Configure the trusted reverse proxy for the portal's HTTPS address.");

        ConfigureSecrets(configuration, stateDirectory);
        configuration["Urls:RootUiUrl"] = origin.GetLeftPart(UriPartial.Authority);
        configuration["Urls:ServerApiBaseUrl"] = internalApi;
        configuration["Urls:TenantBaseDomain"] = "";
        configuration[WebHostDefaults.HttpPortsKey] = "";
        // Direct installs expose only HTTPS. With a proxy, the proxy owns TLS.
        configuration[WebHostDefaults.ServerUrlsKey] = local ? $"https://+:8443;{internalApi}" : "http://+:8080";
        if (local)
            ConfigureLocalHttps(configuration, stateDirectory);
    }

    // Check the receiving socket. Forwarded client addresses cannot identify an internal API call.
    internal static Task RequireHttpsOrLoopback(HttpContext context, RequestDelegate next)
    {
        IPAddress? listener = context.Connection.LocalIpAddress;
        if (context.Request.IsHttps || (listener is not null && IPAddress.IsLoopback(listener)))
            return next(context);

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    private static void ConfigureSecrets(IConfiguration configuration, string stateDirectory)
    {
        string keyRing = KeyRingPath(stateDirectory);
        string jwt = Path.Combine(stateDirectory, "jwt");
        string dashboard = Path.Combine(stateDirectory, "dashboard");
        string password = Path.Combine(stateDirectory, "pfx-password");
        string mfa = Path.Combine(stateDirectory, "mfa.pfx");
        Directory.CreateDirectory(keyRing);
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            File.SetUnixFileMode(stateDirectory, ownerOnly);
            File.SetUnixFileMode(keyRing, ownerOnly);
        }

        // Never replace the certificate needed to decrypt an existing MFA key ring.
        if (!Directory.EnumerateFiles(stateDirectory).Any() && !Directory.EnumerateFileSystemEntries(keyRing).Any())
        {
            using RSA rsa = RSA.Create(3072);
            var request = new CertificateRequest("CN=HomeDesk Go Data Protection", rsa,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            using X509Certificate2 certificate = request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(10));
            string pfxPassword = RandomNumberGenerator.GetHexString(64);
            File.WriteAllBytes(mfa, certificate.ExportPkcs12(Pkcs12ExportPbeParameters.Pbes2Aes256Sha256, pfxPassword));
            File.WriteAllText(password, pfxPassword);
            File.WriteAllText(jwt, RandomNumberGenerator.GetHexString(96));
            File.WriteAllText(dashboard, RandomNumberGenerator.GetHexString(64));
        }

        foreach (string file in new[] { jwt, dashboard, password, mfa })
        {
            if (!File.Exists(file) || new System.IO.FileInfo(file).Length == 0)
                throw new InvalidOperationException("Incomplete portal state. Restore the original secrets and MFA keys from backup.");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead);
        }

        configuration["SecuritySettings:JwtSettings:Key"] = File.ReadAllText(jwt).Trim();
        configuration["TickerQBasicAuth:Username"] = "operator";
        configuration["TickerQBasicAuth:Password"] = File.ReadAllText(dashboard).Trim();
        configuration["TwoFactor:KeyRingPath"] = keyRing;
        configuration["TwoFactor:KeyEncryptionCertificatePath"] = mfa;
        configuration["TwoFactor:KeyEncryptionCertificatePassword"] = File.ReadAllText(password).Trim();
    }

    private static void ConfigureLocalHttps(IConfiguration configuration, string stateDirectory)
    {
        string certificatePath = Path.Combine(stateDirectory, "localhost.crt");
        string keyPath = Path.Combine(stateDirectory, "localhost.key");
        ConfigureHttpsCertificate(certificatePath, keyPath);

        configuration["Kestrel:Certificates:Default:Path"] = certificatePath;
        configuration["Kestrel:Certificates:Default:KeyPath"] = keyPath;
    }

    private static void ConfigureHttpsCertificate(string certificatePath, string keyPath)
    {
        if (!File.Exists(keyPath) || !File.Exists(certificatePath) || ExpiresSoon(certificatePath))
        {
            using RSA rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("localhost");
            names.AddIpAddress(IPAddress.Loopback);
            names.AddIpAddress(IPAddress.IPv6Loopback);
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            var serverAuth = new OidCollection { new("1.3.6.1.5.5.7.3.1") };
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(serverAuth, false));
            DateTimeOffset now = DateTimeOffset.UtcNow;
            using X509Certificate2 certificate = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(365));
            ReplacePem(keyPath, rsa.ExportPkcs8PrivateKeyPem());
            ReplacePem(certificatePath, certificate.ExportCertificatePem());
        }

        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(keyPath, UnixFileMode.UserRead);
        using X509Certificate2 current = X509Certificate2.CreateFromPemFile(certificatePath, keyPath);
        Console.WriteLine($"Localhost certificate SHA-256 fingerprint: {current.GetCertHashString(HashAlgorithmName.SHA256)}");
    }

    private static void ReplacePem(string path, string pem)
    {
        File.WriteAllText(path + ".new", pem);
        File.Move(path + ".new", path, overwrite: true);
    }

    private static bool ExpiresSoon(string path)
    {
        using X509Certificate2 certificate = X509CertificateLoader.LoadCertificateFromFile(path);
        return certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow.AddDays(1);
    }
}
