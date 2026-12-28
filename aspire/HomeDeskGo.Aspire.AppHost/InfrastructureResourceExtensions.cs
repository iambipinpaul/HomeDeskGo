using AditiKraft.Aspire.Hosting.RemoteDocker;
using Microsoft.Extensions.Configuration;

namespace HomeDeskGo.Aspire.AppHost;

internal static class InfrastructureResourceExtensions
{
    public static IResourceBuilder<PostgresServerResource> AddHomeDeskGoPostgres(
        this IDistributedApplicationBuilder builder,
        RemoteDockerOptions? remoteDocker)
    {
        IResourceBuilder<ParameterResource> username = builder.AddParameter("postgresUsername", secret: true);
        IResourceBuilder<ParameterResource> password = builder.AddParameter("postgresPassword", secret: true);
        IResourceBuilder<PostgresServerResource> postgres = builder.AddPostgres("postgres", username, password)
            .WithDataVolume()
            .WithLifetime(ContainerLifetime.Persistent);

        if (remoteDocker is not { IsEnabled: true })
        {
            return postgres.WithContainerName("postgres").WithPgAdmin();
        }

        IConfigurationSection ports = builder.Configuration.GetSection("RemoteDocker");
        int postgresPort = ports.GetValue("PostgresPort", 15432);
        int pgAdminPort = ports.GetValue("PgAdminPort", 15080);
        if (postgresPort is < 1 or > 65535 || pgAdminPort is < 1 or > 65535 || postgresPort == pgAdminPort)
        {
            throw new InvalidOperationException("Choose two distinct valid ports for PostgreSQL and pgAdmin.");
        }

        return postgres
            .WithContainerName("homedeskgo-postgres")
            .WithHostPort(postgresPort)
            .WithEndpoint("tcp", endpoint => endpoint.TargetHost = "127.0.0.1")
            .ForwardViaSsh(remoteDocker)
            .WithPgAdmin(pgAdmin => pgAdmin
                .WithHostPort(pgAdminPort)
                .WithEndpoint("http", endpoint => endpoint.TargetHost = "127.0.0.1")
                .ForwardViaSsh(remoteDocker));
    }
}
