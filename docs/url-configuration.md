# Configure application URLs

HomeDesk Go serves the portal and API from one host for one household. Set `Urls__RootUiUrl` on the server to the exact HTTPS address the browser opens. Include the port if needed. Leave out paths, credentials, query strings and fragments.

| Setup | Browser address |
| --- | --- |
| [Docker Compose](docker.md) | `https://localhost:8443` |
| [Aspire development](development.md) | `https://localhost:7291` |
| [VPS behind a reverse proxy](docker.md#use-a-reverse-proxy) | `https://desk.example.com` (replace with your domain) |

Browser API calls use the same origin. Omit `Urls__ApiBaseUrl`, which prevents this single-host app from starting. Leave `Urls__TenantBaseDomain` empty. The browser reads public settings from `/configuration/urls` at startup. Keep that endpoint available through the proxy.

## Trusted reverse proxies and client addresses

For the [one-file install](../compose.yml), change the public address and add the **immediate proxy’s IP as seen by the container** under `web.environment`. Replace both example values.

```yaml
      Urls__RootUiUrl: https://desk.example.com
      ReverseProxy__KnownProxies__0: 172.18.0.1
```

In this mode the proxy handles HTTPS and secure WebSockets. [Route traffic privately to port 8080](docker.md#use-a-reverse-proxy). Keep the portal’s HTTP port, PostgreSQL and RDP off the public internet.

- Preserve the browser’s `Host` (including any port) and `Origin`. Enable WebSocket upgrades.
- Overwrite `X-Forwarded-Proto` with `https` and `X-Forwarded-For` with the resolved client address. The portal trusts one hop. This keeps login throttling per client.
- Loopback is trusted by default. Add only trusted peers. For a dedicated proxy network, `ReverseProxy__KnownNetworks__0` accepts a narrow CIDR range. Exclude networks shared with untrusted clients.

## Internal server connections

The `home` command and Aspire set `Urls__ServerApiBaseUrl` automatically. The [operator example](compose.example.yaml) uses `http://127.0.0.1:8080` for calls inside the container. This internal address stays on the server. The browser still uses the public HTTPS address.

## Google login

Google sign-in is optional. Set `Authentication__Google__ClientId` and `Authentication__Google__ClientSecret` on the server together. In Compose, put them under `web.environment` in your private file and recreate the web service.

Register the exact browser address followed by `/google-callback` with Google. Examples include `https://localhost:8443/google-callback` for Docker and `https://desk.example.com/google-callback` for a VPS. Update the redirect URI if the domain or port changes.

Keep `/authentication/google/start`, `/google-callback` and `/google-complete` accessible. Use the same tab through sign-in. The server exchanges the authorization code and accepts only a verified email matching an eligible existing account. Google sign-in never creates users or grants roles. [Local MFA](two-factor-authentication.md) still applies.

## Check your setup

Run `docker compose up -d` after changing settings. Open `/configuration/urls` at the public origin and check the root address and Google sign-in flag. If requests return HTTP 403 behind a proxy, verify its source IP and forwarding headers. If login works but the desktop fails to open, check WebSocket forwarding.
