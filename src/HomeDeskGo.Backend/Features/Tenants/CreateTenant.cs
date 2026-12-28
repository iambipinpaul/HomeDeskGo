using HomeDeskGo.Backend.Common.Auth;
using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Features.Tenants.Common;
using HomeDeskGo.Backend.Infrastructure.Notifications;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Enums;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Tenants;
using Mapster;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HomeDeskGo.Backend.Features.Tenants;

public sealed class CreateTenant
{
    internal sealed class Handler(
        TenantDbContext dbContext,
        IServiceProvider serviceProvider,
        ICurrentUser currentUser,
        AppUrls urls,
        TenancyMode tenancyMode = TenantSettings.DefaultMode) : IScopedHandler
    {
        public async Task<Response> CreateAsync(CreateOrUpdateTenantRequest request, CancellationToken cancellationToken)
        {
            if (tenancyMode == TenancyMode.Single)
            {
                return Response.BadRequest("Tenant creation is not allowed in single-tenant mode.");
            }

            request.Id = null;
            var validation = await new CreateOrUpdateTenantRequestValidator(urls).ValidateAsync(request, cancellationToken);
            if (!validation.IsValid)
            {
                return Response.BadRequest(string.Join(" ", validation.Errors.Select(error => error.ErrorMessage)));
            }

            if (request.ValidUpto!.Value.Kind != DateTimeKind.Utc)
            {
                return Response.BadRequest("Send the expiry time in UTC with a Z suffix.");
            }

            bool identifierExists = await dbContext.Tenants.AsNoTracking()
                .AnyAsync(c => c.Identifier.ToLower() == request.Identifier, cancellationToken);
            if (identifierExists)
            {
                return Response.Conflict("Identifier already exists, please try a different identifier.");
            }

            request.Id = Guid.NewGuid().ToString();
            Tenant entity = request.Adapt<Tenant>();
            entity.ValidUpto = request.ValidUpto!.Value;
            entity.CreatedOn = DateTime.UtcNow;
            entity.CreatedById = currentUser.GetUserId();

            using IServiceScope scope = serviceProvider.CreateScope();
            if (!scope.ServiceProvider.GetRequiredService<SMTPEmailSettings>().IsConfigured)
                return Response.CustomError("Configure email delivery before inviting a tenant owner.", 503);

            if (!string.IsNullOrWhiteSpace(currentUser.GetUserId()))
                scope.ServiceProvider.GetRequiredService<ICurrentUserInitializer>()
                    .SetCurrentUserId(currentUser.GetUserId());
            ITenantSetterService tenantSetter = scope.ServiceProvider.GetRequiredService<ITenantSetterService>();
            CurrentTenantDetails currentTenantDetails = entity.Adapt<CurrentTenantDetails>();
            currentTenantDetails.TenantLink =
                TenantLinkBuilder.GetTenantLink(urls, request.Identifier);
            tenantSetter.SetTenant(currentTenantDetails);

            DataSeedService seedService = scope.ServiceProvider.GetRequiredService<DataSeedService>();
            Response identityValidation = await seedService.ValidateOwnerAsync(cancellationToken);
            if (identityValidation.IsError)
                return identityValidation;

            ApplicationDbContext identity = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            SendEmailRequestInput? welcome;
            await using (var transaction = await DomainTransaction.BeginAsync(dbContext, cancellationToken, identity))
            {
                dbContext.Tenants.Add(entity);
                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                    welcome = await seedService.ProvisionAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }
                catch (DbUpdateException exception) when (exception.InnerException is PostgresException
                       { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: TenantDbContext.TenantIdentifierIndexName })
                {
                    return Response.Conflict("Identifier already exists, please try a different identifier.");
                }
            }
            await seedService.QueueWelcomeAsync(welcome);

            return new Response();
        }
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            RouteGroupBuilder tenantGroup = endpointRouteBuilder.MapGroup(ApiRoutes.Tenants)
                .AddFluentValidationFilter();

            tenantGroup.MapPost("/", async (
                    [FromBody] CreateOrUpdateTenantRequest request,
                    [FromServices] Handler handler,
                    CancellationToken cancellationToken) =>
                {
                    Response res = await handler.CreateAsync(request, cancellationToken);
                    return Results.Json(res, statusCode: res.StatusCode);
                })
                .Produces<Response>()
                .MustHavePermission(PermissionAction.Create, PermissionResource.Tenants);
        }
    }
}
