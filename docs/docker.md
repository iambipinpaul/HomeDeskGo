# Run HomeDesk Go with Docker

Use the [VPS quick start](../README.md#quick-start) for a new installation behind an HTTPS reverse proxy. For testing on the computer running Docker, [run locally](#run-locally). For an existing deployment, [back up your data before upgrading](#stop-back-up-and-upgrade).

Both setups use Linux containers and [Compose image mounts](https://docs.docker.com/reference/compose-file/services/#long-syntax-5). Use a recent Docker Engine and Compose or a Portainer Docker Standalone environment with image mount support. The VPS stack was tested with Docker Engine 29.9, Compose 2.40.3 and Portainer CE 2.45.6.

## Pull the image

The [VPS file](../deploy/compose.proxy.yml) uses `ghcr.io/iambipinpaul/homedeskgo:latest`. For a repeatable deployment, [pin a release tag](homedesk-go.md#private-container-image). In the [local file](../compose.yml), replace `replace-with-release-tag` with a release that includes the `home` command.

For the private image, use a GitHub account with package access and a [classic token](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-container-registry#authenticating-to-the-container-registry) with `read:packages`. Keep the token out of the Compose file.

- **Portainer** — Under **Registries**, add `ghcr.io` with your GitHub username and the token as the password. Give the target environment access to the registry.
- **Docker Compose** — Run `docker login ghcr.io -u YOUR_GITHUB_USERNAME` on the Docker host. Enter the token at the password prompt.

For an offline app image, run `docker load -i homedeskgo-linux-amd64.tar.gz` and set `image: &image homedeskgo:local`. Docker still needs the official `postgres:17-alpine` image. A locally loaded app or a public package needs no GitHub login.

## Run locally

Use this option for private testing on the Docker host. The [local file](../compose.yml) publishes `8443:8443` on all host interfaces. Block public access at the firewall or change the mapping to `127.0.0.1:8443:8443` for local access only.

1. Save the local file in an empty, private folder. Set the image, your email and two different strong passwords. Optionally [add a computer](#add-a-pc).
2. Run `docker compose up -d` and open [https://localhost:8443](https://localhost:8443). Check the self-signed certificate’s SHA-256 fingerprint against `docker compose logs web` before trusting it for this site.
3. Sign in with your admin credentials. Set up your authenticator, save the recovery codes privately and sign in again with a fresh code. [Clear the setup password](#credentials).
4. Choose a computer, enter its credentials and select **Connect**. Select **Disconnect** when finished.

## Startup and migrations

On a fresh database, PostgreSQL reads the initialization directory from the portal image. It creates the `homedeskgo` account with ownership of the application database and no cluster administrator privileges. The `postgres` administrator remains available through the local socket for maintenance.

The health check gives PostgreSQL time to start before HomeDesk Go connects. The portal runs the packaged migrator on each start and accepts connections only after pending migrations succeed. Use one portal instance.

## Use a reverse proxy

The [VPS stack](../deploy/compose.proxy.yml) connects only the portal to your existing proxy network. It publishes no host ports. The proxy handles browser HTTPS and forwards to `http://homedeskgo:8080`. Set these values under `x-settings` in your private copy.

| Setting | Value |
| --- | --- |
| `portal-url` | The full HTTPS address you open in your browser, without a path. |
| `proxy-network` | The name of your proxy’s existing Docker network. |
| `proxy-ip` | The proxy container’s stable IP on that network. Check the container’s **Connected networks** in Portainer. |
| `pc-host` | Your computer’s Tailscale IP. The VPS must be able to reach its RDP port. |

Enable HTTPS and WebSocket upgrades at the proxy. Preserve the original `Host` (including any port) and `Origin`. Set `X-Forwarded-Proto` to `https` and overwrite `X-Forwarded-For` with the client address. [Trust only your proxy](url-configuration.md#trusted-reverse-proxies-and-client-addresses).

### Adapt the local file

If you already use the [local file](../compose.yml), keep `command: ["home"]` and the `portal` volume. Set these two values under `web.environment`. Use your browser’s HTTPS origin and the address of the immediate proxy **as seen by the container**.

```yaml
      Urls__RootUiUrl: https://desk.example.com
      ReverseProxy__KnownProxies__0: 172.18.0.1
```

- **Proxy on the same Docker network** — Remove `web.ports` and forward to `http://web:8080`. Trust the proxy container’s stable IP.
- **Proxy on the VPS host** — Replace the port mapping with `"127.0.0.1:8080:8080"` and forward to `http://127.0.0.1:8080`. The proxy address is usually the Docker network gateway. Keep port 8080 private.

Run `docker compose up -d` and open your domain. The proxy supplies the browser certificate. HomeDesk Go keeps migration and MFA setup automatic, without a local HTTPS certificate or CA bundle. Restrict the VPS’s Tailscale access to the intended PCs and RDP ports.

## Add a PC

Keep the remote computer awake with a compatible RDP server running. Windows Pro, Enterprise and Education can host Remote Desktop. Windows Home lacks the built-in server. Linux can use xrdp. A Mac needs a compatible RDP server because macOS Screen Sharing uses VNC.

For the VPS stack, set `pc-host` to the first computer’s Tailscale IP. Allow the VPS to reach its RDP port over Tailscale. The browser needs only HTTPS access to the portal. For local testing, uncomment the example in `web.environment` and use a private address reachable from the container. Inside Docker, `localhost` refers to the container itself.

For another computer, add the following under the portal service’s `environment`. Use consecutive indexes and unique IDs.

```yaml
      Rdp__Computers__1__Id: study
      Rdp__Computers__1__Name: Study PC
      Rdp__Computers__1__Host: study.example.invalid
      Rdp__Computers__1__Port: 3389
```

[Redeploy the portal](#credentials). The owner and [authorized users](homedesk-go.md#desktop-access) see PC names. Enter the remote computer’s credentials only in the viewer. See [destination rules](homedesk-go.md#configure-computers).

## Credentials

After the first successful sign-in, change **only** the setup password line to `admin-password: &admin-password ''`. In Portainer, save the edited stack with **Update the stack**. With Compose, run `docker compose up -d --no-deps --force-recreate homedeskgo` for the VPS file or replace `homedeskgo` with `web` for the local file. Your sign-in password stays valid.

- Keep your edited file private (`chmod 600 compose.yml` on Linux or macOS). Use single quotes, double any embedded single quote and write `$$` for a literal `$`. Use an encrypted disk. Anyone with Docker access can inspect settings. Avoid sharing raw logs or `docker compose config` output.
- `admin-email` and `admin-password` create the first owner only. To change your password later, choose **Change password** under your name. [Email](homedesk-go.md#optional-email) and [Google sign-in](url-configuration.md#google-login) are optional. MFA remains required.
- Keep `database-password` in the file. Editing it alone cannot rotate the password stored in PostgreSQL.

## Stop, back up and upgrade

**Switching to the renamed image?** In your existing stack, change only the portal image reference to `ghcr.io/iambipinpaul/homedeskgo:latest` or a pinned release. Keep the same Compose project, database, volumes, MFA keys and certificate password. Verify that the new image pulls successfully before recreating the portal. Recreating it ends active desktop sessions.

`docker compose down` keeps your data. **Do not add `-v`.** Losing the portal keys can lock you out. Keep the same project directory and volume names.

1. Stop the stack. Back up `database` and `portal` together with your private file and previous image tag. PostgreSQL holds encrypted authenticator records. The `portal` volume holds the keys needed to read them. Encrypt the backups, restore both volumes in isolation and verify sign-in with your existing authenticator.
2. Update the image tag, run `docker compose pull` and then `docker compose up -d`.
3. Check `docker compose ps -a`, sign in and verify the PC list. If rollback is needed, restore the matching image, database and keys together.

**Earlier single-file preview** — Replace the old `SSL_CERT_FILE` setting with `Urls__RootUiUrl: https://localhost:8443` or use the proxy settings above. Keep the existing volumes.

**Earlier two-file preview** — Do not start the new stack against an existing database with an empty `portal` volume. Stop and back up the old project first. Keep its project name (`homedeskgo`), original `postgres:17` image and database volume. Switching an existing data directory to Alpine can change text sorting. Use a logical dump and restore for that change. Before startup, copy the old `private` volume contents into `.homedeskgo/` in the new `portal` volume, `keys` into `.homedeskgo/keys/` and `identity` into `.aspnet/DataProtection-Keys/`. Preserve restricted permissions and ownership by the app user (UID 1654). Reuse your database password and leave the owner password blank.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Missing MFA keys after a restore | Stop the stack and restore the matching `portal` and `database` backups. A new key cannot unlock existing records. Keep your recovery codes private. |
| Unknown image mount or subpath | Update both Docker Engine and Compose. Check that the chosen app image supports this setup. |
| Browser cannot connect | Wait for migrations. Check `docker compose ps -a` and `docker compose logs --tail=50 homedeskgo` privately. For the local file, use `web` as the service name. Check the configured HTTPS address. |
| Certificate warning | Check the SHA-256 fingerprint against `docker compose logs web`. Restart the web service within a day of expiry to renew the certificate, then check the new fingerprint. |
| Authenticator rejects the code | Check both clocks and use a fresh code. See [MFA recovery](two-factor-authentication.md). |
| No computers appear | Verify the settings and role, then recreate the web service. An empty catalog is valid. |
