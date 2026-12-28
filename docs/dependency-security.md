# Dependency security maintenance

Package versions are centralized in `Directory.Packages.props`. `Directory.Build.props` enables NuGet auditing for all direct and transitive packages and treats every reported vulnerability severity (NU1901–NU1904) as an error. Do not disable the audit or suppress its findings to make a restore pass.

The application stays on .NET 10. ASP.NET Core and EF Core packages use the 10.0.16 servicing release. `RuntimeFrameworkVersion` establishes the same runtime minimum. ASP.NET Core OpenAPI requires Microsoft.OpenApi 2.13.0 or later in the 2.x line. Aspire SDK/hosting packages stay on the compatible 13.6 servicing line.

Some parent libraries still request older transitive packages. Explicit references establish these patched floors without migrating the scheduler or build framework to a different major version:

| Consumer | Explicit security floor | Reason |
| --- | --- | --- |
| Aspire AppHost | MessagePack 2.5.307 | StreamJsonRpc requests an older 2.5 release. This version stays within its supported major version. |
| Backend | Microsoft.Bcl.Cryptography 10.0.16 | JwtBearer pulls in IdentityModel.Tokens, which requests 10.0.2. UI.Web inherits the patched version from Backend. |
| Backend and its consumers | Newtonsoft.Json 13.0.4 | TickerQ Dashboard's legacy ASP.NET dependency graph requests 11.0.2. |
| Build tool | System.Security.Cryptography.Xml 10.0.16 | Replaces Fallout's older XML dependency and requires the matching patched System.Security.Cryptography.Pkcs 10.0.16. |
| Aspire AppHost and build tool | YamlDotNet 18.1.2 | Aspire and Fallout request older versions affected by [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h). |

Web projects receive patched XML/PKCS assemblies from the ASP.NET Core shared framework. The test project and migrator exit probe explicitly reference that framework as well, enabling the SDK to prune the legacy dashboard's redundant XML package graph. Do not add a redundant XML package reference to web projects or suppress the SDK's package-pruning diagnostics.

Keep these references until the parent graph resolves safe versions without them. Review the resolved dependency graph before removing a floor; fixing a package in a private design-time graph alone does not protect downstream projects.

After [setting up HomeDesk Go](development.md), run these checks from the repository root with current advisory data.

```bash
dotnet restore HomeDeskGo.slnx
dotnet list HomeDeskGo.slnx package --vulnerable --include-transitive --no-restore
dotnet build HomeDeskGo.slnx --no-restore
dotnet test tests/HomeDeskGo.Tests/HomeDeskGo.Tests.csproj --no-restore
```

The build tool's nested `build/Directory.Build.props` explicitly imports the root policy. Keep that import; otherwise the normal nearest-file lookup would bypass the audit and runtime minimum for this project.

A clean audit means the configured advisory source reported no known vulnerabilities at the time of the check. Security review and production configuration checks are still necessary.
