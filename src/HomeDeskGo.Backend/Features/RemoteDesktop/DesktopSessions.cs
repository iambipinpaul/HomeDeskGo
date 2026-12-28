using System.Security.Claims;
using HomeDeskGo.Contracts.Common.Auth;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace HomeDeskGo.Backend.Features.RemoteDesktop;

// Only logout cancels active streams. Short-lived revocations use the existing
// PostgreSQL cache so a restart cannot make a signed-out JWT usable again.
public sealed class DesktopSessions(IOptions<JwtSettings> settings, IDistributedCache cache)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Login, Group> _active = [];

    public async Task<Lease> ConnectAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        Login login = GetLogin(principal) ?? throw new UnauthorizedAccessException();
        Group group;
        lock (_gate)
        {
            if (!_active.TryGetValue(login, out group!))
                _active[login] = group = new Group();

            group.Count++;
        }

        // Register first. A concurrent logout either cancels this group or
        // has already recorded the revocation before the following lookup.
        var lease = new Lease(group.Token, () => Release(login, group));
        try
        {
            if (await cache.GetAsync(login.Key, cancellationToken) is not null)
                throw new UnauthorizedAccessException();

            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public async Task<bool> IsSignedOutAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default) =>
        GetLogin(principal) is not { } login || await cache.GetAsync(login.Key, cancellationToken) is not null;

    public async Task SignOutAsync(ClaimsPrincipal principal)
    {
        Login login = GetLogin(principal) ?? throw new UnauthorizedAccessException();
        try
        {
            // Include tokens rotated just before the refresh row was revoked.
            await cache.SetAsync(login.Key, [1], new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(settings.Value.TokenExpirationInMinutes)
            });
        }
        finally
        {
            Disconnect(login);
        }
    }

    private void Disconnect(Login login)
    {
        Group? group;
        lock (_gate)
            _active.Remove(login, out group);

        if (group is not null)
        {
            using (group.Stop)
                group.Stop.Cancel();
        }
    }

    private void Release(Login login, Group group)
    {
        lock (_gate)
        {
            if (--group.Count == 0 && _active.GetValueOrDefault(login) == group)
            {
                _active.Remove(login);
                group.Stop.Dispose();
            }
        }
    }

    private static Login? GetLogin(ClaimsPrincipal principal)
    {
        string? user = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        string? session = principal.FindFirstValue(AppClaimTypes.SessionId);
        return string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(session)
            ? null : new Login(user, session);
    }

    private readonly record struct Login(string UserId, string SessionId)
    {
        public string Key => $"logout:{UserId.Length}:{UserId}:{SessionId}";
    }

    private sealed class Group
    {
        public int Count;
        public CancellationTokenSource Stop { get; } = new();
        public CancellationToken Token { get; }
        public Group() => Token = Stop.Token;
    }

    public sealed class Lease(CancellationToken disconnected, Action release) : IDisposable
    {
        private Action? _release = release;
        public CancellationToken Disconnected { get; } = disconnected;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
