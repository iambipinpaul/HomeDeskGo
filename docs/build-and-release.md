# Build and release HomeDesk Go

Run commands from the repository root. Follow [the setup guide](development.md) to install the .NET SDK and Aspire CLI. Restore the pinned FreeRDP client before building the application or publishing its container.

```sh
pwsh -NoProfile -File scripts/setup-client.ps1
dotnet build HomeDeskGo.slnx -c Release
dotnet test tests/HomeDeskGo.Tests -c Release --no-build
node --test tests/fullscreen.test.mjs tests/viewer-events.test.mjs tests/viewer-lifecycle.test.mjs
```

The optional [Fallout build](../build/Build.cs) also supports `dotnet run --project build/_build.csproj -- --target Validate --configuration Release`. This restores, builds and tests the .NET solution. Run the viewer tests separately.

See [verification](homedesk-go.md#verify-the-application) for the disposable PostgreSQL databases and live desktop acceptance checks.

## Test the Docker quick start

Run `bash tests/operations/verify-compose.sh` from a clean checkout on Linux with Docker Engine and Compose supporting image mounts, Bash, OpenSSL, jq and Python 3. Leave port 8443 free. Use a clean shell with no application settings exported.

The script builds a local image with the .NET SDK. It checks both web projects with harmless sample files to ensure private settings and keys stay out of the published assets. Setting `HOMEDESKGO_IMAGE` skips the build and this check.

The test checks the shipped port mapping, then binds the test stack to loopback. It uses disposable credentials and PostgreSQL, enrolls an authenticator, removes the setup password and recreates the portal. A new code from the original authenticator must unlock the PC list. The script removes its containers and volumes afterwards.

## Continuous integration

[Application validation](../.github/workflows/validation.yml) runs on pull requests, pushes to `main` and manual runs. It checks the development container startup, a fresh Compose installation, the reverse-proxy example and operator recovery. It migrates a separate database for the Chromium test, exercises both desktop routes with local listeners and runs the .NET and JavaScript suites.

## Private image release

After a successful push or manual validation on `main`, [the release workflow](../.github/workflows/release.yml) confirms the validated commit is still at the tip of `main`. It sets up the .NET SDK, checks package visibility and supplies the job’s automatic GitHub token through standard input. Only this workflow has package write permission.

The [Fallout build](../build/Build.cs) keeps `Validate` as the default. Its explicit `BuildAndPublishDockerImage` target signs in to GHCR, uses the [portal project](../src/UI/HomeDeskGo.UI.Web/HomeDeskGo.UI.Web.csproj) and the .NET SDK’s `DefaultContainer` profile to publish Linux x64 and ARM64 images and signs out even if publishing fails. The workflow verifies package privacy and the commit tag after publishing. A pull request cannot start a release. Use the commit tag from a release containing the packaged migrator in your private copy of `compose.yml`. The workflow requires a private package. Before a public launch, review this visibility check and change GHCR package visibility separately from the repository.

See [image tags and registry permissions](homedesk-go.md#private-container-image) and [the deployment checklist](homedesk-go.md#prepare-a-private-host) before rolling out a build.
