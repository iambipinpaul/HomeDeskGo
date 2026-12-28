# HomeDesk Go operator guide

## Security limits

Keep the portal on a trusted network for version one. A private container registry restricts image downloads, while access to the running portal depends on your network and sign-in policy.

- **One web instance.** Active desktop connections are tracked in the process that accepted them. Keep a single combined host so explicit sign-out can close every stream for the login. A shared database alone cannot send disconnects across replicas.
- **Portal sign-in.** Google requires a verified email matching an existing eligible account. Password, Google and passkey sign-ins all require a local authenticator code or single-use recovery code. Users without an authenticator can only [complete enrollment](two-factor-authentication.md#user-workflow). Review accounts created by earlier releases and disable any that should no longer have access.
- **Browser access.** Use a trusted device even in a private window. A private window cannot prevent the device from recording credentials or desktop activity. If the browser can reach the portal over HTTPS and WSS, it does not need its own Tailscale client. The web host needs a private route to each PC.
- **Connection-time authorization.** The server checks the JWT and current desktop permission on each new desktop WebSocket, including reconnects. Token expiry or permission removal can leave an already-open desktop running. There is no custom idle timer, absolute cutoff or periodic relay revalidation. Select **Disconnect**, sign out and close all private windows before leaving the device. Explicit sign-out closes desktops associated with that login.
- **Temporary RDP host trust.** The browser runs a pinned contributor-built FreeRDP preview. Its trust-on-first-use certificate store is temporary. A fresh viewer cannot detect that the PC’s certificate changed since the last connection. Keep RDP encryption enabled, limit network routes to intended hosts and review persistent host verification before wider use. Review source provenance, license notices, advisories and the archive checksum before changing the [pinned dependency](../third-party/freerdp-client.json).

## How it works

1. Password, Google and passkey sign-ins all require an authenticator code or single-use recovery code. Accounts without an authenticator can only complete setup. The portal checks desktop permission before listing computers or rendering a desktop page.
2. The server checks the portal token, current desktop permission, browser origin, binary subprotocol and selected computer ID whenever a new desktop WebSocket opens. It resolves the configured destination and relays ordered bytes to the RDP server over a private route.
3. Enter your Windows username and password for each connection. FreeRDP WebAssembly handles Windows sign-in, desktop rendering and input in the browser. No extra portal authenticator code is required to connect.
4. **Play remote audio** and **Share microphone for this session** start checked. Clear either option before connecting to turn it off. Microphone sharing requires browser permission, which the browser may remember. Click inside the desktop to enable sound if needed.
5. **Fullscreen** hides the portal controls. Move the pointer to the top center, tap there or press **Ctrl+Alt+Home** to reach **Exit fullscreen** and **Disconnect**. **Esc** also exits fullscreen. **Disconnect** releases the relay, viewer and media devices.

The browser uses the portal origin for both Blazor controls and the separate RDP WebSocket. The Windows machine receives RDP traffic and never needs the portal JWT.

## Desktop access

The root Admin role receives `Permissions.RemoteDesktop.Connect` by default. On an existing installation, application startup adds catalog permissions that the active root Admin role has never held. It preserves previously removed grants and leaves all other roles unchanged. This requires no special database migration. Existing administrators can sign in again to refresh the menu.

The Basic role has no desktop access by default. To give other users access, follow these steps.

1. Sign in as an administrator and open **Account → Roles** in the root portal. Create a separate role such as **Desktop access**, select `Permissions.RemoteDesktop.Connect` and save it.
2. Open **Account → Users**. Assign the role to each authorized user and keep their other roles selected.
3. Have those users sign in again to refresh the menu. Verify the intended accounts can see the configured computers.

The permission covers all configured computers. Each request for the PC list, desktop page or a new relay connection checks current role grants. Windows still requires its own credentials. A desktop connection within a valid session needs no additional portal MFA code.

## Configure computers

The combined host reads `Rdp:Computers` from ASP.NET Core configuration. The shipped [server settings](../src/UI/HomeDeskGo.UI.Web/appsettings.json) contain an empty list. For a local test, the following JSON illustrates the array shape. Use private operator configuration for actual machines.

```json
{
  "Rdp": {
    "Computers": [
      { "Id": "office", "Name": "Office", "Host": "office.example.invalid", "Port": 3389 },
      { "Id": "studio", "Name": "Studio", "Host": "studio.example.invalid", "Port": 3389 }
    ]
  }
}
```

For Portainer, set the same entries as indexed environment variables on the web service. Replace the example hosts with private DNS names or Tailscale addresses reachable from the application.

```text
Rdp__Computers__0__Id=office
Rdp__Computers__0__Name=Office
Rdp__Computers__0__Host=office.example.invalid
Rdp__Computers__0__Port=3389
Rdp__Computers__1__Id=studio
Rdp__Computers__1__Name=Studio
Rdp__Computers__1__Host=studio.example.invalid
Rdp__Computers__1__Port=3389
```

- Number entries consecutively from zero. ASP.NET Core merges settings by index. Keep the shipped array empty when using environment variables so that removed machines do not survive as JSON defaults.
- Use unique case-insensitive IDs beginning with an ASCII letter or digit. The remaining characters may include letters, digits, periods, underscores and hyphens. Provide a nonblank display name and a port from 1 through 65535. Invalid entries prevent startup.
- A host must be a DNS name or an allowed IP address. The relay checks every resolved address before connecting. Supported destinations are loopback, RFC 1918 addresses, the Tailscale shared IPv4 range and IPv6 unique local addresses. A mixed public and private DNS response fails the check.
- Enter the Windows username and password in the browser for each connection. Older computer entries with `UserName` still load, but the portal ignores that setting. The computer list returns only IDs and display names. Keep account names out of both fields, and keep real host details, credentials and screenshots out of Git, issue text, logs and container images.
- Restart the app after changing the list. An empty list allows sign-in but offers no connections. The portal has no PC administration screen.

## Prepare a private host

For automatic migrations and key setup, use the [VPS quick start](../README.md#quick-start) or [run locally](docker.md#run-locally).

Use the [single-host Compose example](compose.example.yaml) with an existing PostgreSQL database and private reverse proxy. Supply `HOMEDESKGO_IMAGE` with the [private image](#private-container-image) pinned to a release, `PROXY_NETWORK` with the proxy’s existing Docker network and the following settings through your deployment secret provider. The example passes named variables into the `homedeskgo` service. Leave optional variables unset when unused. Repeat the four indexed RDP entries in the service environment for each additional computer.

1. **Database.** Back up PostgreSQL and run the packaged migrator once before starting this reverse-proxy deployment. Use the same image as the web service. Run `docker run --rm --network "$PROXY_NETWORK" -e ConnectionStrings__appDb "$HOMEDESKGO_IMAGE" migrate` with the connection string exported privately. Stop on migration failure. For separate database roles, use migration credentials for this step and supply the web service with its own runtime credentials. This manual step only applies to the advanced example.
2. **Secrets.** Use the deployment secret provider. Set `Bootstrap__RootEmail` (default `admin@example.com`) and a private `Bootstrap__RootPassword` for a new database, a unique random `SecuritySettings__JwtSettings__Key` of at least 32 UTF-8 bytes, and private `TickerQBasicAuth__Username` and `TickerQBasicAuth__Password` settings. Remove the bootstrap secret after provisioning. Use consistent issuer and audience settings for issuance, refresh and validation. Never run a shared instance with Development defaults.
3. **Authentication.** Supply a stable private `TwoFactor__KeyEncryptionCertificatePassword` to the Compose example. Its one-time initializer creates the certificate in `mfa-cert` and grants the application access to `mfa-keys`. Persist the [protected MFA key ring](two-factor-authentication.md#production-key-storage) and back up the encryption certificate separately. Keep the key ring writable by the application and mount private keys with restricted access. Use a stable HTTPS hostname for [passkeys](passkeys.md). For Google sign-in, set `Authentication__Google__ClientId` and the server-side `Authentication__Google__ClientSecret`. Register the exact root origin plus `/google-callback` as the [redirect URI](url-configuration.md#google-login).
4. **HTTPS and WSS.** Set `Urls__RootUiUrl` to the external HTTPS origin. The Compose example defaults `Urls__TenantBaseDomain` to an empty string and `Urls__ServerApiBaseUrl` to `http://127.0.0.1:8080`. Override these only when your domain or internal origin requires it. Omit `Urls__ApiBaseUrl` in single-host mode. Trust only the immediate proxy through `ReverseProxy__KnownProxies__0` or a narrow CIDR through `ReverseProxy__KnownNetworks__0`. Follow [trusted proxy guidance](url-configuration.md#trusted-reverse-proxies-and-client-addresses).
5. **Proxy and routing.** Terminate TLS at your trusted ingress. Preserve the public host and origin, overwrite forwarded headers and enable WebSocket upgrades for Blazor and `/api/rdp/ws`. Preserve the application’s Content Security Policy and the viewer’s cross-origin isolation headers. Exclude authorization headers, cookies, query strings, credentials, payloads and desktop content from proxy logs, traces and error reports. Ensure the application’s network can resolve and reach the configured private hosts over Tailscale or another private route. Restrict routes and ACLs to the needed PCs and ports. Do not expose home RDP ports to the internet.

Route the proxy to `homedeskgo:8080`. After successful migration, authenticator enrollment and first sign-in, remove `Bootstrap__RootPassword` from the service environment and recreate the web container. Verify the owner can sign in with the same password and a fresh authenticator code. Rotate existing credentials through the portal's password-change flow. Changing the bootstrap secret alone has no effect on provisioned accounts.

The portal’s `Content-Security-Policy` permits same-origin scripts and uses a fresh nonce for the Blazor import map. The `wasm-unsafe-eval` directive allows WebAssembly compilation for Blazor and FreeRDP. Keep the response header paired with its HTML. Respect `Cache-Control: no-store` and avoid injecting scripts or rewriting the import map at the proxy.

## Optional email

Leave SMTP settings unset to run without a mail server. The owner can sign in, enroll an authenticator, use recovery codes and change their password. Email invitations, password reset links and email verification codes are unavailable. Existing Google-only accounts need SMTP for first enrollment. Store your sign-in details and recovery codes securely.

To enable mail, add the following settings to the web service environment (under `web.environment` in the quick start) and recreate the web container. Supply both a host and a sender address. Set the username and password together if the provider requires authentication. Verify STARTTLS delivery to a controlled mailbox before relying on recovery by email.

| Variable | Value |
| --- | --- |
| `SMTPEmailSettings__Host` | SMTP server hostname reachable from the container |
| `SMTPEmailSettings__Port` | STARTTLS submission port, defaults to `587` |
| `SMTPEmailSettings__UserName` | SMTP account name, if required |
| `SMTPEmailSettings__Password` | Private SMTP credential, if required |
| `SMTPEmailSettings__SenderEmail` | Sender address authorized by the provider |
| `SMTPEmailSettings__SenderName` | Optional display name, such as `HomeDesk Go` |

## Verify the application

Complete the [Aspire CLI setup](development.md) first. The AppHost requires the 13.6.5 CLI bundle and `aspire` on your `PATH` during the build. Run the following commands from the repository root in Bash.

For PostgreSQL integration coverage, supply `KRAFTER_TEST_POSTGRES` and `KRAFTER_TEST_OAUTH_POSTGRES` as connection strings to **two dedicated disposable test databases**. Never point them at application data. Relational tests can skip without these settings. Check the test counts and skip summaries.

```bash
set -euo pipefail
pwsh -NoProfile -File scripts/setup-client.ps1
dotnet build HomeDeskGo.slnx -c Release
dotnet test tests/HomeDeskGo.Tests -c Release --no-build
mapfile -d '' -t viewer_tests < <(find tests -type f -name '*.test.mjs' ! -path '*/node_modules/*' -print0)
test "${#viewer_tests[@]}" -gt 0
node --test "${viewer_tests[@]}"
```

Automated relay tests use local targets. Perform a separate end-to-end acceptance check with an authorized PC and a disposable account. Keep browser tracing off.

1. Verify anonymous requests and pending MFA setup disclose no machine details. Complete first-time setup and sign in again with a fresh code. Verify a user without desktop permission cannot list PCs, open a desktop page or connect. For an authorized user, verify both configured names appear. Check that the browser reports no Content Security Policy violations during sign-in and desktop use.
2. Select a computer and confirm the required Windows username and password fields are empty, even with a legacy `UserName` setting. Enter the credentials and confirm the expected desktop appears. Verify keyboard and pointer input and status changes. After a failed login or disconnect, confirm the fields are empty and focus returns to the username.
3. Select **Fullscreen**. The desktop should fill a matching display with no permanent controls. Check pointer alignment near all four corners. Move the pointer to the top center, tap there or press **Ctrl+Alt+Home** to reveal the controls. Try **Exit fullscreen** and **Esc**. The viewer scales the fixed session to fit. A different display shape or server-selected resolution can leave borders to avoid cropping or stretching. Reconnect on the new display to request its aspect ratio.
4. Use a PC that allows RDP audio playback and recording redirection. Confirm **Play remote audio** and **Share microphone for this session** start checked. Clear microphone sharing before connecting. Click inside the desktop, then play a Windows test sound. Verify it plays locally with no microphone prompt. Disconnect during playback and confirm the sound stops and microphone sharing stays unchecked on the same form. Reconnect with playback off and verify silence.
5. Open the computer again and leave both options checked. Use Windows Sound Recorder with the remote audio input, allow browser access if prompted and record a short test phrase. Play it back with headphones and delete the recording. Verify the browser’s microphone indicator clears on disconnect or tab close. Repeat with permission denied. The desktop and playback should remain usable and the viewer should report that input is unavailable.
6. Disconnect, reconnect and close the tab. Verify the selected target connection releases each time. Signing out on one device should leave another login’s desktop untouched. A new connection using a signed-out or expired credential must fail.
7. Check that no Windows password persists in browser storage. Verify that logs and relay URLs contain no credentials and that logs contain no desktop content. Record only sanitized results. A successful TCP connection alone does not verify Windows login or rendering.

## Private container image

The pull request check also starts a disposable portal on loopback HTTPS with a separate migrated database. [The Chromium check](../tests/operations/verify-portal.mjs) verifies light and dark sign-in on desktop and mobile widths, including a saved choice after reload. It enrolls the owner, verifies that setup alone grants no PC access and signs in with a fresh authenticator code. It checks the portal and viewer security policies, selects each of two computers and confirms that FreeRDP sends initial traffic only to the selected test listener. It checks fullscreen layout and controls, microphone permissions, loading the audio processor, disconnect and sign-out. The fixture has no Windows server. Keep the live rendering, input and audio checks above as separate operator tests.

The [read-only validation workflow](../.github/workflows/validation.yml) runs for pull requests, pushes to `main` and manual dispatch. Only a successful push or manual validation on the current `main` commit can start [image publishing](../.github/workflows/release.yml). The workflow checks GHCR privacy, runs the [Fallout publishing target](../build/Build.cs) and verifies visibility and the commit tag afterwards. Fallout uses the .NET SDK to publish the web app and matching migrator together for Linux x64 and ARM64.

The private image is `ghcr.io/iambipinpaul/homedeskgo`, with tags `sha-<full-commit-SHA>` and `latest`. Use the commit tag to identify a build and pin its digest for a reproducible rollout. It runs as the non-root `app` user. Its default command starts the web app on HTTP port 8080 behind the HTTPS proxy. The `home` command applies migrations, prepares keys and serves local HTTPS or private HTTP behind a trusted reverse proxy. The `migrate` command applies migrations and exits. Use a private registry credential with package read access for pulls. CI uses its scoped GitHub token for publishing. Server rollout, database changes and live infrastructure remain under operator control.
