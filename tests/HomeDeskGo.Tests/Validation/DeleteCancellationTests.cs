using HomeDeskGo.Backend.Features.Roles;
using HomeDeskGo.Backend.Features.Tenants;
using HomeDeskGo.Backend.Features.Users;
using HomeDeskGo.Tests.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace HomeDeskGo.Tests.Validation;

public sealed class DeleteCancellationTests
{
    [Fact]
    public async Task AbortedDeletesStopBeforeChangingTrackedState()
    {
        using var harness = new MfaHarness();
        using MfaScope scope = harness.Scope();
        var user = await scope.AddUserAsync();
        var canceled = new CancellationToken(canceled: true);
        var users = ActivatorUtilities.CreateInstance<DeleteUser.Handler>(scope.Services);
        var roles = ActivatorUtilities.CreateInstance<DeleteRole.Handler>(scope.Services);
        var tenants = ActivatorUtilities.CreateInstance<DeleteTenant.Handler>(scope.Services);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => users.DeleteAsync(user.Id, canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => roles.DeleteAsync("test-role", canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tenants.DeleteAsync("test", canceled));
        Assert.False(user.IsDeleted);
        Assert.False(scope.Db.ChangeTracker.HasChanges());
    }
}
