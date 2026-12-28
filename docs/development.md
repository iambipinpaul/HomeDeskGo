# Develop with Aspire

The [HomeDeskGo solution](../HomeDeskGo.slnx) uses the [Krafter single-host template](https://www.nuget.org/packages/AditiKraft.Krafter.Templates/0.0.23) with one tenant. The ASP.NET Core host serves the Blazor UI and backend. Aspire starts PostgreSQL, runs the migrator and starts the app.

Install the .NET 10 SDK, PowerShell 7, a container runtime for Aspire’s database, and Node.js 24 for the browser regression tests. Use a trusted development HTTPS certificate.

The AppHost uses the Aspire CLI bundle. Install the matching CLI once and keep the .NET global tools directory on your `PATH`. On Linux or macOS use the following commands.

```sh
dotnet tool install --global Aspire.Cli --version 13.6.5
export PATH="$HOME/.dotnet/tools:$PATH"
aspire setup
```

## First run

Use a dedicated development database on a trusted machine. The PostgreSQL volume survives restarts. Set secrets **before launching Aspire**.

**Upgrading after the repository move** — Aspire uses the AppHost path to generate the PostgreSQL volume name. The first launch from the repository root can select an empty volume and run migrations automatically. If you need existing data, identify the old volume and back up the database before starting Aspire. Keep the original volume until you have verified your data.

**Existing volume** — Keep the current database credentials. To rotate them, change the password in PostgreSQL and update `Parameters:postgresPassword` together. Changing an environment variable alone cannot update an initialized volume. If the portal already has an owner, use its password-change flow to rotate the password, especially if the first run used a public default. Skip the one-time bootstrap step for that database.

**New volume** — Choose different private passwords for PostgreSQL and the portal owner. Save both in a password manager. From the repository root, use PowerShell 7 to store development secrets for the AppHost. The masked prompts keep passwords out of command history.

```powershell
$appHost = 'aspire/HomeDeskGo.Aspire.AppHost'
$dbPassword = Read-Host 'New PostgreSQL password' -MaskInput
$ownerPassword = Read-Host 'New portal owner password' -MaskInput
try {
    if ([string]::IsNullOrWhiteSpace($dbPassword) -or $dbPassword.Trim() -eq 'postgres' -or
        $dbPassword -ceq $ownerPassword -or [string]::IsNullOrWhiteSpace($ownerPassword) -or
        $ownerPassword.Length -lt 6) { throw 'Choose distinct private passwords.' }
    @{
        'Parameters:postgresPassword' = $dbPassword
        'Bootstrap:RootEmail' = 'admin@example.com'
        'Bootstrap:RootPassword' = $ownerPassword
    } | ConvertTo-Json | dotnet user-secrets set --project $appHost
    if ($LASTEXITCODE -ne 0) { throw 'Secret setup failed. Stop before starting Aspire.' }
} finally {
    Remove-Variable dbPassword, ownerPassword
}
```

The AppHost reads `Parameters:postgresUsername` (default `postgres`) and `Parameters:postgresPassword` for PostgreSQL, passes the connection string to the migrator and portal, and forwards the optional `Bootstrap:RootEmail` and one-time `Bootstrap:RootPassword` to the web process. Environment equivalents on the AppHost are `Parameters__postgresUsername`, `Parameters__postgresPassword`, `Bootstrap__RootEmail` and `Bootstrap__RootPassword`. Use .NET user secrets only for local development. Keep the public Development JWT and dashboard settings confined to isolated testing. Follow the [private deployment checklist](homedesk-go.md#prepare-a-private-host) for a shared machine.

For [remote Docker](#remote-docker), complete its configuration first. Otherwise restore the pinned browser client and launch from the repository root.

```sh
pwsh -NoProfile -File scripts/setup-client.ps1
dotnet build HomeDeskGo.slnx -c Release
aspire run --launch-profile https
```

The setup script verifies the downloaded FreeRDP archive and extracts the audio worklet for the portal’s content security policy. See [build and test instructions](build-and-release.md).

### After provisioning

Wait for the migrator to succeed and open the portal’s HTTPS endpoint from the dashboard (normally `https://localhost:7291`). Enter your chosen email (default `admin@example.com`) and owner password. No SMTP server is required. On first use, [set up an authenticator](two-factor-authentication.md#user-workflow), verify the first six-digit code and save your recovery codes securely. Sign in again using the next authenticator code. Remove the one-time setting from the AppHost, also unset any environment override and restart. Confirm the same owner can sign in. The initializer skips owner creation when the database has user or role history.

```sh
dotnet user-secrets remove --project aspire/HomeDeskGo.Aspire.AppHost Bootstrap:RootPassword
```

A fresh portal has no computers. [Configure your computers](homedesk-go.md#configure-computers) on the server and restart the portal.

The combined application serves the UI, HTTP APIs and Blazor circuits. Set `Urls__RootUiUrl` to the exact HTTPS origin. See [URL and trusted proxy configuration](url-configuration.md), [passkeys](passkeys.md) and [protected MFA keys and recovery](two-factor-authentication.md). Configure Google credentials privately and register the origin with the `/google-callback` path. To grant access, create a user in the portal with the email address Google verifies. Limit network access to trusted users.

For a standalone database, provide `ConnectionStrings__appDb` to the migrator and web process. Run `dotnet run --project src/HomeDeskGo.Backend.Migrator` and require a zero exit code before starting `src/UI/HomeDeskGo.UI.Web`. Back up the database and MFA key ring before upgrades.

**Upgrading an existing portal** — At startup the portal adds new permissions, including `Permissions.RemoteDesktop.Connect`, to the active root Admin role. It preserves previous removals and leaves other roles unchanged. Existing administrators can sign in again to refresh the menu. [Grant desktop access to other roles](homedesk-go.md#desktop-access) as needed.

## Remote Docker

The existing AppHost uses [AditiKraft.Aspire.Hosting.RemoteDocker 0.1.0](https://www.nuget.org/packages/AditiKraft.Aspire.Hosting.RemoteDocker/0.1.0) with Aspire 13.6.5. PostgreSQL and pgAdmin can run on a trusted Docker machine. The migrator and portal run on your development machine and use the forwarded database connection. The portal still needs its own route to each RDP computer.

1. Set up Docker CLI access over OpenSSH. Use a directly resolvable host on port 22, verify the host fingerprint, and confirm `docker --host ssh://deploy@your-host ps` works without a prompt. Check that ports 15432 and 15080 are free on both machines. Use a dedicated development database because the migrator runs automatically.
2. From the repository root, copy the [example](../aspire/HomeDeskGo.Aspire.AppHost/remote-docker.example.json) to the ignored file below. Set `DockerHost`, `SshUser` and `SshKeyFile`. For password-based forwarding, replace `SshKeyFile` with `SshPassword` in user secrets. Docker CLI access must still work independently. Leave `DOCKER_CONTEXT` and `DOCKER_HOST` unset. An exported `DOCKER_HOST` overrides the configured Docker host.
3. Complete [first-run provisioning](#first-run) for the remote volume before launching. Both Docker modes use Aspire’s `Parameters:postgresPassword` secret. For an existing volume, use its current database password. Import the SSH settings into the AppHost’s user secrets with Bash.

```bash
host=aspire/HomeDeskGo.Aspire.AppHost
cp "$host/remote-docker.example.json" "$host/appsettings.Local.json"
# Edit appsettings.Local.json before importing it.
dotnet user-secrets set --project "$host" < "$host/appsettings.Local.json"
pwsh -NoProfile -File scripts/setup-client.ps1
aspire run --launch-profile https
```

The AppHost registers SSH forwarding once in run mode. The package opens both tunnels on `BeforeStartEvent` and closes them at shutdown. Manifest generation skips SSH. PostgreSQL uses `127.0.0.1:15432` and pgAdmin uses [http://127.0.0.1:15080](http://127.0.0.1:15080). Override `RemoteDocker:PostgresPort` and `RemoteDocker:PgAdminPort` only if needed. Keep both ports on loopback. Aspire's pgAdmin has no separate sign-in.

The SSH.NET tunnel is independent of Docker's OpenSSH connection. If using a key, supply a file readable without a passphrase. This package version does not verify the tunnel host against OpenSSH's known hosts. Use only a trusted private network.

Stopping the AppHost closes the tunnels. The remote `homedeskgo-postgres` container and its volume persist. To return to local Docker, remove the Docker host setting and unset any exported `DOCKER_HOST`. Restore your local PostgreSQL credentials if they differ.

```bash
dotnet user-secrets remove --project aspire/HomeDeskGo.Aspire.AppHost RemoteDocker:DockerHost
```

## Build the local Compose image from source

With Docker running, use the .NET SDK from the repository root. This example targets Linux x64. For ARM64, replace both occurrences of `linux-x64` with `linux-arm64`.

```sh
pwsh -NoProfile -File scripts/setup-client.ps1
dotnet publish -m:1 src/UI/HomeDeskGo.UI.Web -c Release -r linux-x64 \
  -p:PublishProfile=DefaultContainer -p:ContainerImageFormat=Docker \
  -p:ContainerRuntimeIdentifiers=linux-x64 -p:ContainerRegistry= \
  -p:ContainerRepository=homedeskgo -p:ContainerImageTag=local
```

The empty registry sends the image to local Docker. Set `image: &image homedeskgo:local` in a private copy of [compose.yml](../compose.yml) and follow the [local setup](docker.md#run-locally).
