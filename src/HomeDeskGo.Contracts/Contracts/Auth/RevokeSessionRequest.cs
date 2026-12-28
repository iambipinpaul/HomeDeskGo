namespace HomeDeskGo.Contracts.Contracts.Auth;

public sealed class RevokeSessionRequest
{
    public string Token { get; set; } = string.Empty;
}
