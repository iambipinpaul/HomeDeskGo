namespace HomeDeskGo.Contracts.Contracts.Auth;

public sealed record TwoFactorStatusResponse(bool IsEnabled, int RecoveryCodesRemaining, bool HasPassword)
{
    public DateTimeOffset? RecoveryReplacementExpiresAt { get; init; }
}
