namespace HomeDeskGo.Contracts.Contracts.Auth;

public sealed record RecoveryCodesResponse(IReadOnlyList<string> Codes);
