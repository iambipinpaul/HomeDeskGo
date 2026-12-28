using System;
using Fallout.Common;
using Fallout.Common.CI.GitHubActions;
using Fallout.Common.IO;
using Fallout.Common.Tooling;
using Fallout.Common.Tools.Docker;
using Fallout.Common.Tools.DotNet;

internal partial class Build : FalloutBuild
{
    public static int Main() => Execute<Build>(x => x.Validate);

    [Parameter("Configuration to build - Default is 'Debug' (local) or 'Release' (server)")]
    private readonly Configuration Configuration = IsLocalBuild ? Configuration.Debug : Configuration.Release;

    private AbsolutePath SolutionPath => RootDirectory / "HomeDeskGo.slnx";

    private AbsolutePath PortalProject => RootDirectory / "src" / "UI" / "HomeDeskGo.UI.Web" / "HomeDeskGo.UI.Web.csproj";

    private AbsolutePath TestProjectPath => RootDirectory / "tests" / "HomeDeskGo.Tests" / "HomeDeskGo.Tests.csproj";

    private Target Restore => _ => _
        .Executes(() => DotNetTasks.DotNetRestore(settings => settings.SetProjectFile(SolutionPath)));

    private Target Compile => _ => _
        .DependsOn(Restore)
        .Executes(() => DotNetTasks.DotNetBuild(settings => settings
            .SetProjectFile(SolutionPath)
            .SetConfiguration(Configuration)
            .EnableNoRestore()));

    private Target Test => _ => _
        .DependsOn(Compile)
        .Executes(() => DotNetTasks.DotNetTest(settings => settings
            .SetProjectFile(TestProjectPath)
            .SetConfiguration(Configuration)
            .EnableNoBuild()
            .EnableNoRestore()));

    private Target Validate => _ => _
        .Description("Restore, build and test the application without publishing or deploying")
        .DependsOn(Test);

    private Target BuildAndPublishDockerImage => _ => _
        .Description("Publish the validated HomeDesk Go portal to GitHub Container Registry")
        .Executes(() =>
        {
            GitHubActions actions = GitHubActions.Instance;
            string revision = Environment.GetEnvironmentVariable("VALIDATED_SHA");
            if (actions?.EventName != "workflow_run" || actions.Ref != "refs/heads/main" ||
                string.IsNullOrWhiteSpace(revision))
                throw new InvalidOperationException("Publishing requires a validated main revision in GitHub Actions.");

            // Receive the job token on stdin so it never appears in the process arguments.
            const string registry = "ghcr.io";
            DockerTasks.DockerLogin(login => login
                .SetServer(registry)
                .SetUsername(actions.Actor)
                .SetProcessAdditionalArguments("--password-stdin"));
            try
            {
                DotNetTasks.DotNetPublish(publish => publish
                    .SetProject(PortalProject)
                    .SetConfiguration(Configuration.Release)
                    .SetProperty("PublishProfile", "DefaultContainer")
                    .SetProperty("ContainerRepository", actions.Repository.ToLowerInvariant())
                    .SetProcessEnvironmentVariable("ContainerImageTags", $"sha-{revision};latest")
                    .SetProperty("PublishRepositoryUrl", "true")
                    .SetProperty("RepositoryUrl", $"https://github.com/{actions.Repository}")
                    .SetProperty("SourceRevisionId", revision));
            }
            finally
            {
                DockerTasks.DockerLogout(logout => logout.SetServer(registry));
            }
        });
}
