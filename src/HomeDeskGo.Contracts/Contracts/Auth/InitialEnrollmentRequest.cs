using FluentValidation;

namespace HomeDeskGo.Contracts.Contracts.Auth;

public sealed class InitialEnrollmentRequest
{
    public string ChallengeId { get; set; } = string.Empty;
    public TwoFactorManagementRequest? Proof { get; set; }
}

public sealed class InitialEnrollmentRequestValidator : AbstractValidator<InitialEnrollmentRequest>
{
    public InitialEnrollmentRequestValidator()
    {
        RuleFor(x => x.ChallengeId).NotEmpty().Length(64);
        RuleFor(x => x.Proof!).SetValidator(new TwoFactorManagementRequestValidator()).When(x => x.Proof is not null);
    }
}
