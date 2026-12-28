using System.ComponentModel.DataAnnotations;
using HomeDeskGo.Backend.Common;
using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Features.Roles.Common;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Infrastructure.Jobs;
using HomeDeskGo.Backend.Infrastructure.Notifications;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Common.Validation;
using HomeDeskGo.Contracts.Contracts.Roles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Features.Tenants.Common;

public sealed class DataSeedService(
    ITenantGetterService tenantGetterService,
    IJobService jobService,
    ApplicationDbContext applicationDbContext,
    TenantDbContext tenantDbContext,
    RoleManager<ApplicationRole> roleManager,
    UserManager<ApplicationUser> userManager,
    IConfiguration configuration,
    IHostEnvironment environment) : IScopedHandler
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        CurrentTenantDetails tenant = tenantGetterService.Tenant;
        if (string.IsNullOrWhiteSpace(tenant.Id) || string.IsNullOrWhiteSpace(tenant.TenantLink))
            throw new InvalidOperationException("Set the tenant before provisioning its identity data.");
        cancellationToken.ThrowIfCancellationRequested();
        if (applicationDbContext.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Save pending changes before provisioning tenant identity data.");

        SendEmailRequestInput? welcome;
        await using (var transaction = await DomainTransaction.BeginAsync(applicationDbContext, cancellationToken,
            tenant.Id == SeedDataConstants.RootTenant.Id ? tenantDbContext : null))
        {
            welcome = await ProvisionAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        await QueueWelcomeAsync(welcome);
    }

    // The caller owns the registry/identity transaction and must queue the returned email after commit.
    internal async Task<SendEmailRequestInput?> ProvisionAsync(CancellationToken cancellationToken)
    {
        CurrentTenantDetails tenant = tenantGetterService.Tenant;
        cancellationToken.ThrowIfCancellationRequested();
        if (applicationDbContext.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Save pending changes before provisioning tenant identity data.");
        if (applicationDbContext.Database.IsRelational())
        {
            if (applicationDbContext.Database.CurrentTransaction is null)
                throw new InvalidOperationException("Provisioning requires an identity transaction.");
            string key = $"tenant-bootstrap:{tenant.Id}";
            await applicationDbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
        }
        applicationDbContext.ChangeTracker.Clear();
        bool isRoot = tenant.Id == SeedDataConstants.RootTenant.Id;
        // Any identity history means this is an existing or partially provisioned tenant.
        // Include soft-deleted rows without losing tenant isolation. Never repair roles,
        // restore removed permissions, or recreate an intentionally deleted owner.
        if (await applicationDbContext.Users.IgnoreQueryFilters().AnyAsync(
                user => user.TenantId == tenant.Id, cancellationToken) ||
            await applicationDbContext.Roles.IgnoreQueryFilters().AnyAsync(
                role => role.TenantId == tenant.Id, cancellationToken))
        {
            if (isRoot) await SeedNewAdminPermissionsAsync(cancellationToken);
            return null;
        }

        string password;
        if (isRoot)
        {
            string? configuredPassword = configuration["Bootstrap:RootPassword"];
            if (!environment.IsDevelopment() &&
                (string.IsNullOrWhiteSpace(configuredPassword) || configuredPassword == SeedDataConstants.DefaultPassword))
                throw new InvalidOperationException("Configure Bootstrap:RootPassword with a non-default password before provisioning a new production root account.");
            password = string.IsNullOrWhiteSpace(configuredPassword) ? SeedDataConstants.DefaultPassword : configuredPassword;
            if (password.Length > PasswordLimits.MaximumLength)
                throw new InvalidOperationException("Bootstrap:RootPassword exceeds the supported login password length.");
        }
        else
        {
            password = PasswordGenerator.GeneratePassword();
        }
        ApplicationUser owner = CreateOwner();
        // Use Identity's configured password rules before staging any identity rows.
        foreach (IPasswordValidator<ApplicationUser> validator in userManager.PasswordValidators)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureSucceeded(await validator.ValidateAsync(userManager, owner, password));
        }
        Response identityValidation = await UserIdentityValidation.ValidateAsync(userManager, owner, cancellationToken);
        if (identityValidation.IsError)
            throw new InvalidOperationException(identityValidation.Message);
        ApplicationRole basic = await CreateRoleAsync(RoleConstants.Basic, PermissionCatalog.Basic, cancellationToken);
        ApplicationRole admin = await CreateRoleAsync(RoleConstants.Admin,
            isRoot ? PermissionCatalog.All : PermissionCatalog.Admin, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        EnsureSucceeded(await userManager.CreateAsync(owner, password));
        cancellationToken.ThrowIfCancellationRequested();

        foreach (ApplicationRole role in new[] { basic, admin })
            applicationDbContext.UserRoles.Add(new ApplicationUserRole
            {
                RoleId = role.Id, UserId = owner.Id, CreatedById = owner.Id
            });
        await applicationDbContext.SaveChangesAsync(cancellationToken);

        if (!isRoot)
            return await AccountInvitation.CreateAsync(userManager, owner, tenant);

        // The migration seeds the registry with the default address. Update it in
        // the same transaction as the new owner when a custom login is configured.
        if (owner.Email is { } email && email != SeedDataConstants.RootUser.EmailAddress)
        {
            Tenant? root = await tenantDbContext.Tenants.SingleOrDefaultAsync(t => t.Id == tenant.Id, cancellationToken);
            if (root is not null)
            {
                root.AdminEmail = email;
                await tenantDbContext.SaveChangesAsync(cancellationToken);
            }
        }

        return null;
    }

    internal async Task QueueWelcomeAsync(SendEmailRequestInput? welcome)
    {
        // This is a separate durable job boundary after identity commit. A failed enqueue is
        // surfaced by IJobService; credentials are never queued for rolled-back identities.
        if (welcome is not null)
            await jobService.EnqueueAsync(welcome, nameof(Jobs.SendEmailJob), CancellationToken.None);
    }

    internal Task<Response> ValidateOwnerAsync(CancellationToken cancellationToken)
        => UserIdentityValidation.ValidateAsync(userManager, CreateOwner(), cancellationToken);

    private ApplicationUser CreateOwner()
    {
        bool isRoot = tenantGetterService.Tenant.Id == SeedDataConstants.RootTenant.Id;
        string email = isRoot ? GetRootEmail() : tenantGetterService.Tenant.AdminEmail;
        return new ApplicationUser
        {
            Id = isRoot ? SeedDataConstants.RootUser.Id : Guid.NewGuid().ToString(),
            FirstName = isRoot ? SeedDataConstants.RootUser.FirstName : "Admin",
            LastName = isRoot ? SeedDataConstants.RootUser.LastName : "User",
            Email = email,
            UserName = email,
            IsActive = true,
            IsOwner = true
        };
    }

    private string GetRootEmail()
    {
        string? email = configuration["Bootstrap:RootEmail"]?.Trim();
        if (string.IsNullOrEmpty(email))
            return SeedDataConstants.RootUser.EmailAddress;
        if (!TextValue.IsValid(email) || !new EmailAddressAttribute().IsValid(email))
            throw new InvalidOperationException("Bootstrap:RootEmail must be a valid email address.");
        return email;
    }

    private async Task<ApplicationRole> CreateRoleAsync(string name,
        IReadOnlyList<PermissionDefinition> permissions, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var role = new ApplicationRole(name, name) { Id = Guid.NewGuid().ToString() };
        EnsureSucceeded(await roleManager.CreateAsync(role));
        cancellationToken.ThrowIfCancellationRequested();
        AddPermissions(role.Id, permissions);
        return role;
    }

    private async Task SeedNewAdminPermissionsAsync(CancellationToken cancellationToken)
    {
        // Only extend a provisioned root installation, under the existing bootstrap lock.
        string? roleId = await applicationDbContext.Roles
            .Where(role => role.Name == RoleConstants.Admin && applicationDbContext.Users.Any(user => user.IsOwner))
            .Select(role => role.Id).SingleOrDefaultAsync(cancellationToken);
        if (roleId is null) return;

        // Including soft-deleted claims distinguishes an intentional revocation from a new catalog entry.
        var recorded = await applicationDbContext.RoleClaims.IgnoreQueryFilters()
            .Where(claim => claim.TenantId == SeedDataConstants.RootTenant.Id && claim.RoleId == roleId &&
                claim.ClaimType == AppClaimTypes.Permission)
            .Select(claim => claim.ClaimValue).ToHashSetAsync(cancellationToken);
        var additions = PermissionCatalog.All.Where(permission => !recorded.Contains(permission.Name)).ToArray();
        if (additions.Length == 0) return;

        AddPermissions(roleId, additions);
        await applicationDbContext.SaveChangesAsync(cancellationToken);
    }

    private void AddPermissions(string roleId, IEnumerable<PermissionDefinition> permissions)
    {
        foreach (PermissionDefinition permission in permissions)
            applicationDbContext.RoleClaims.Add(new ApplicationRoleClaim
            {
                RoleId = roleId,
                ClaimType = AppClaimTypes.Permission,
                ClaimValue = permission.Name
            });
    }

    private static void EnsureSucceeded(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException("Tenant identity provisioning failed: " +
                string.Join(" ", result.Errors.Select(error => error.Description)));
    }
}
