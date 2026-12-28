namespace HomeDeskGo.Contracts.Contracts.Auth;

public sealed record TwoFactorChallengeResponse(string Id, DateTimeOffset ExpiresAt)
{
    public InitialEnrollmentProof? Enrollment { get; init; }
}

public enum InitialEnrollmentProof { PrimaryVerified, Password, Email }
