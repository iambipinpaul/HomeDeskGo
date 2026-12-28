#!/usr/bin/env bash
# Only the private Compose file is placed in the installation directory.
set +x
set -euo pipefail
umask 077
project="homedeskgo-test-$(openssl rand -hex 8)"

check_ports() {
    docker compose -p "$project" -f compose.yml config --format json |
        jq -e --arg ip "$1" '.services |
            (.postgres.ports | length == 0) and
            (.web.ports | length == 1 and (.[0] |
                (.host_ip // "") == $ip and .published == "8443" and .target == 8443 and .protocol == "tcp"))' >/dev/null
}

# The README copy and downloadable VPS stack must stay identical and private.
awk '/^```yaml$/ { copy=1; next } copy && /^```$/ { exit } copy' README.md |
    cmp -s - deploy/compose.proxy.yml || {
        echo "Update the README Compose block to match deploy/compose.proxy.yml." >&2
        exit 1
    }
docker compose -p "$project" -f deploy/compose.proxy.yml config --format json |
    jq -e '.networks.proxy.external and
        all(.services[]; (.ports | length) == 0) and
        (.services.homedeskgo.networks | keys == ["default", "proxy"]) and
        (.services.postgres.networks | keys == ["default"])' >/dev/null

# Validate the shipped mapping without starting any containers on it.
check_ports ""

publish_local_image() (
    pwsh -NoProfile -File scripts/setup-client.ps1

    portal=src/UI/HomeDeskGo.UI.Web
    image=$(dotnet msbuild "$portal/HomeDeskGo.UI.Web.csproj" -nologo -getProperty:ContainerRegistry,ContainerRepository |
        jq -er '.Properties | .ContainerRegistry + "/" + .ContainerRepository')
    docker compose -f compose.yml config --images | grep -Fx "$image:replace-with-release-tag" >/dev/null
    docker compose -f deploy/compose.proxy.yml config --images | grep -Fx "$image:latest" >/dev/null

    # Cover both the SDK's JSON copy and both projects' static web assets.
    probes=()
    trap 'rm -rf -- "${probes[@]}"' EXIT
    for source in "$portal" "$portal/wwwroot" "$portal.Client/wwwroot"; do
        probe=$(mktemp -d "$source/private-check.XXXXXXXX")
        probes+=("$probe")
        printf '{}\n' > "$probe/public.json"
        for name in appsettings.Local.json appsettings.Local.Test.json appsettings.Test.Local.json \
            secrets.json SeCrEtS.json .env .env.Test key-test.xml test.pfx test.p12 test.pem test.key test.KEY; do
            printf '{}\n' > "$probe/$name"
        done
    done

    dotnet publish -m:1 "$portal" -c Release -r linux-x64 \
        -p:PublishProfile=DefaultContainer -p:ContainerImageFormat=Docker -p:ContainerRuntimeIdentifiers=linux-x64 \
        -p:ContainerRegistry= -p:ContainerRepository="$project" -p:ContainerImageTag=local
    output="$portal/bin/Release/net10.0/linux-x64"
    docker image inspect "$project:local" --format '{{json .Config.Labels}}' |
        jq -e '.["org.opencontainers.image.title"] == "HomeDesk Go" and
            .["org.opencontainers.image.authors"] == "Bipin Paul" and
            .["org.opencontainers.image.licenses"] == "MIT"' >/dev/null
    cmp LICENSE "$output/publish/LICENSE"
    test -s "$output/publish/appsettings.json"
    test -s "$output/publish/wwwroot/fonts/inter-latin-wght-normal.woff2"
    grep -Fq 'The Inter Project Authors' "$output/publish/wwwroot/fonts/Inter-OFL.txt"
    grep -Fq 'Radzen Ltd' "$output/publish/THIRD-PARTY-NOTICES.md"
    test -s "$output/publish/notices/OpenTelemetry/THIRD-PARTY-NOTICES.TXT"
    for probe in "${probes[@]}"; do
        relative=${probe#"$portal"/}
        relative=${relative#"$portal.Client"/}
        test -s "$output/publish/$relative/public.json"
    done
    private=$(find "$output" \( -iname 'appsettings.Local*.json' -o -iname 'appsettings.*.Local.json' \
        -o -iname secrets.json -o -iname '.env' -o -iname '.env.*' ! -iname '.env*.example' -o -iname 'key-*.xml' \
        -o -iname '*.pfx' -o -iname '*.p12' -o -iname '*.pem' -o -iname '*.key' \
        -o -type f -path '*/private-check.*/*' ! -name 'public.json*' \) -print -quit)
    if [[ -n "$private" || -e "$output/publish/appsettings.Development.json" ]]; then
        echo "Private files reached portal build or publish output." >&2
        exit 1
    fi
)

if [[ -z "${HOMEDESKGO_IMAGE:-}" ]]; then
    publish_local_image
    HOMEDESKGO_IMAGE="$project:local"
fi

mfa_test="$PWD/tests/operations/verify-compose-mfa.py"
work=$(mktemp -d)
compose=(docker compose -p "$project" -f "$work/compose.yml")
cleanup() {
    local status=0
    "${compose[@]}" down -v --remove-orphans >/dev/null || status=$?
    rm -f "$work/compose.yml" "$work/localhost.crt"
    rmdir "$work"
    return "$status"
}
owner=$(openssl rand -hex 24)
database=$(openssl rand -hex 24)
# Keep the generated passwords out of process arguments.
sed -f - compose.yml > "$work/compose.yml" <<SED
s|^  image: .*|  image: \&image $HOMEDESKGO_IMAGE|
s/db-password ''/db-password '$database'/
s/admin-password ''/admin-password '$owner'/
s/"8443:8443"/"127.0.0.1:8443:8443"/
s/admin@example.com/owner@example.test/
SED
cd "$work"
trap cleanup EXIT

check_ports 127.0.0.1
"${compose[@]}" up -d --no-build
# The shell-free app image has no cat or openssl executable.
for attempt in {1..90}; do
    if "${compose[@]}" cp web:/home/app/.homedeskgo/localhost.crt localhost.crt 2>/dev/null; then break; fi
    sleep 1
done
test -s localhost.crt
check_role() {
    "${compose[@]}" exec -T postgres psql -U postgres -d homedeskgo -Atc \
        "SELECT NOT rolsuper AND rolcanlogin FROM pg_roles WHERE rolname = 'homedeskgo'" | grep -qx t
}
check_role
"${compose[@]}" exec -T postgres psql -U postgres -d homedeskgo -Atc \
    "SELECT rolpassword IS NULL FROM pg_authid WHERE rolname = 'postgres'" | grep -qx t
printf '%s\n' "$owner" | python3 "$mfa_test" "${compose[@]}"
check_role
if ! "${compose[@]}" run --rm --no-deps web migrate >/dev/null 2>&1; then
    echo "Standalone migration failed." >&2
    exit 1
fi
echo "Migrations, owner enrollment and fresh authenticator sign-in after web recreation passed without SMTP."
