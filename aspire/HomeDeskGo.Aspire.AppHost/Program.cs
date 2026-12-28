using AditiKraft.Aspire.Hosting.RemoteDocker;
using HomeDeskGo.Aspire.AppHost;

IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);

// The package connects on BeforeStart, which also runs during manifest generation.
RemoteDockerOptions? remoteDocker = builder.ExecutionContext.IsRunMode
    ? builder.AddRemoteDockerSshForwarding()
    : null;

IResourceBuilder<PostgresDatabaseResource> database = builder.AddHomeDeskGoPostgres(remoteDocker)
    .AddDatabase("appDb");

// Migrator
string solutionRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", ".."));
string migratorProject = Path.Combine(solutionRoot, "src", "HomeDeskGo.Backend.Migrator",
    "HomeDeskGo.Backend.Migrator.csproj");

IResourceBuilder<ExecutableResource> migrator = builder.AddExecutable(
        "app-migrator",
        "dotnet",
        solutionRoot,
        "run",
        "--project",
        migratorProject,
        "--no-launch-profile")
    .WithReference(database)
    .WithEnvironment("DOTNET_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WaitFor(database);

// Single combined host (API + Blazor UI in one process)
IResourceBuilder<ProjectResource> app = builder.AddProject<Projects.HomeDeskGo_UI_Web>("krafter-app")
    .WithExternalHttpEndpoints()
    .WithReference(database)
    .WaitForCompletion(migrator);

// Existing databases can start without the one-time provisioning settings.
if (!string.IsNullOrWhiteSpace(builder.Configuration["Bootstrap:RootEmail"]))
{
    app.WithEnvironment("Bootstrap__RootEmail",
        builder.AddParameterFromConfiguration("rootEmail", "Bootstrap:RootEmail", secret: true));
}

if (!string.IsNullOrWhiteSpace(builder.Configuration["Bootstrap:RootPassword"]))
{
    app.WithEnvironment("Bootstrap__RootPassword",
        builder.AddParameterFromConfiguration("rootPassword", "Bootstrap:RootPassword", secret: true));
}

// Server HTTP calls use the local endpoint. Browser calls stay on their current origin.
// Inject the app's own HTTPS endpoint so Refit calls loop back correctly.
app.WithEnvironment("Urls__ServerApiBaseUrl", app.GetEndpoint("https"));

builder.Build().Run();
