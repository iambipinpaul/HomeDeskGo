<h1 align="center">HomeDesk Go</h1>

<p align="center">
  Control your home computer from a browser. No Remote Desktop client to install.
</p>

<p align="center">
  <img src="docs/connection.svg" width="680" alt="Your browser connects over HTTPS to HomeDesk Go on your VPS. The VPS reaches your home computer over Tailscale.">
</p>

## What you need

- **Home computer** — Keep it awake with a Remote Desktop (RDP) server running. Windows Pro includes one. Linux can use xrdp. Macs need a separate RDP server.
- **Virtual private server (VPS)** — Install Docker and use an [HTTPS reverse proxy](docs/docker.md#use-a-reverse-proxy) with WebSocket support.
- **Tailscale** — [Connect both machines](https://tailscale.com/kb/1017/install) so the VPS can reach your computer privately. Never expose RDP to the internet.

## Quick start

Paste the [Compose file](deploy/compose.proxy.yml) into **Portainer → Stacks → Add stack → Web editor** or save it as `compose.yml` in a new private folder. You can also [build the image locally](docs/development.md#build-the-local-compose-image-from-source).

<details>
<summary><strong>Show Docker Compose file</strong></summary>

```yaml
# Edit this section in your private copy. Write $$ for a literal dollar sign.
x-settings:
  portal-url: &url 'https://desk.example.com'
  proxy-network: &network 'proxy'          # Existing Docker network.
  proxy-ip: &proxy '172.20.0.2'            # Proxy container IP on that network.
  pc-host: &pc 'home-pc.example.invalid'   # Your computer's Tailscale IP.
  admin-email: &email 'admin@example.com'
  admin-password: &admin-password ''       # Clear after the first successful sign-in.
  database-password: &db-password ''
  image: &image ghcr.io/iambipinpaul/homedeskgo:latest

services:
  homedeskgo:
    image: *image
    command: ["home"]
    restart: unless-stopped
    networks: [default, proxy]
    depends_on:
      postgres:
        condition: service_healthy
    environment:
      Urls__RootUiUrl: *url
      ReverseProxy__KnownProxies__0: *proxy
      Bootstrap__RootEmail: *email
      Bootstrap__RootPassword: *admin-password
      ConnectionStrings__appDb: Host=postgres;Database=homedeskgo;Username=homedeskgo;GSS Encryption Mode=Disable
      PGPASSWORD: *db-password
      Rdp__Computers__0__Id: home
      Rdp__Computers__0__Name: Home PC
      Rdp__Computers__0__Host: *pc
      Rdp__Computers__0__Port: 3389
    volumes:
      - portal:/home/app

  postgres:
    image: postgres:17-alpine
    restart: unless-stopped
    environment:
      POSTGRES_DB: homedeskgo
      POSTGRES_PASSWORD: *db-password
    volumes:
      - database:/var/lib/postgresql/data
      - type: image
        source: *image
        target: /docker-entrypoint-initdb.d
        read_only: true
        image:
          subpath: app/postgres-init
    healthcheck:
      test: ["CMD", "pg_isready", "-h", "localhost", "-U", "homedeskgo"]
      interval: 5s
      retries: 18

networks:
  proxy:
    external: true
    name: *network

volumes:
  portal:
  database:
```

</details>

1. **Configure.** Edit `x-settings` at the top. Use your computer’s Tailscale IP and two different strong passwords.
2. **Deploy.** Choose **Deploy the stack** or run `docker compose up -d`. Point your proxy to `http://homedeskgo:8080`.
3. **Sign in.** Open your domain, set up your authenticator app and save the recovery codes. [Clear the setup password in Compose](docs/docker.md#credentials).
4. **Connect.** Choose **Computers → Home PC**, enter your computer’s username and password, then select **Connect**.

---

[Docker guide](docs/docker.md) · [Add a computer](docs/docker.md#add-a-pc) · [Manage access](docs/homedesk-go.md#desktop-access) · [Security](docs/homedesk-go.md#security-limits) · [Contribute](CONTRIBUTING.md) · [MIT](LICENSE) · [Notices](THIRD-PARTY-NOTICES.md)
