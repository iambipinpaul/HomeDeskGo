using HomeDeskGo.Backend.Common.Extensions;
using LinqKit;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Features.Tenants.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Tenants;

namespace HomeDeskGo.Backend.Features.Tenants;

public sealed class GetTenants
{
    internal sealed class Handler(TenantDbContext dbContext) : IScopedHandler
    {
        private static readonly HashSet<string> QueryProperties = new(StringComparer.OrdinalIgnoreCase)
        {
            nameof(TenantDto.Id), nameof(TenantDto.Name), nameof(TenantDto.Identifier), nameof(TenantDto.AdminEmail),
            nameof(TenantDto.ValidUpto), nameof(TenantDto.IsActive), nameof(TenantDto.CreatedOn),
            nameof(TenantDto.CreatedById), nameof(TenantDto.IsDeleted), nameof(TenantDto.DeleteReason)
        };

        public async Task<Response<PaginationResponse<TenantDto>>> GetAsync(
            GetRequestInput requestInput,
            CancellationToken cancellationToken)
        {
            if (requestInput.History)
            {
                return Response<PaginationResponse<TenantDto>>.BadRequest(
                    "Tenant history is not supported. Request current or deleted tenants instead.");
            }

            ExpressionStarter<Tenant>? predicate = PredicateBuilder.New<Tenant>(true);
            if (!string.IsNullOrWhiteSpace(requestInput.Id))
            {
                predicate = predicate.And(c => c.Id == requestInput.Id);
            }

            IQueryable<Tenant> tenants = requestInput.IsDeleted
                ? dbContext.Tenants.IgnoreQueryFilters().Where(tenant => tenant.IsDeleted)
                : dbContext.Tenants;
            IQueryable<TenantDto> query = tenants.Where(predicate).Select(tenant => new TenantDto
            {
                Id = tenant.Id,
                Name = tenant.Name,
                Identifier = tenant.Identifier,
                AdminEmail = tenant.AdminEmail,
                ValidUpto = tenant.ValidUpto,
                IsActive = tenant.IsActive,
                CreatedById = tenant.CreatedById,
                IsDeleted = tenant.IsDeleted,
                CreatedOn = tenant.CreatedOn,
                DeleteReason = tenant.DeleteReason
            });

            if (!query.TryApplyListQuery(requestInput, QueryProperties, out query, out string error))
            {
                return Response<PaginationResponse<TenantDto>>.BadRequest(error);
            }

            if (!string.IsNullOrWhiteSpace(requestInput.Query))
            {
                string search = requestInput.Query.ToLowerInvariant();
                query = query.Where(tenant => (tenant.Name ?? "").ToLower().Contains(search) ||
                    (tenant.Identifier ?? "").ToLower().Contains(search));
            }

            List<TenantDto> res =
                await query.PageBy(requestInput).ToListAsync(cancellationToken);

            return new Response<PaginationResponse<TenantDto>>
            {
                Data = new PaginationResponse<TenantDto>(res,
                    await query.CountAsync(cancellationToken),
                    requestInput.SkipCount, requestInput.MaxResultCount)
            };
        }
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            RouteGroupBuilder tenant = endpointRouteBuilder.MapGroup(ApiRoutes.Tenants).AddFluentValidationFilter();

            tenant.MapGet("/", async
                (
                    [FromServices] Handler service, [AsParameters] GetRequestInput requestInput,
                    CancellationToken cancellationToken) =>
                {
                    Response<PaginationResponse<TenantDto>> res =
                        await service.GetAsync(requestInput, cancellationToken);
                    return Results.Json(res, statusCode: res.StatusCode);
                })
                .Produces<Response<PaginationResponse<TenantDto>>>()
                .MustHavePermission(PermissionAction.View, PermissionResource.Tenants);
        }
    }
}
