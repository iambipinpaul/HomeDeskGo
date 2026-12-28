using HomeDeskGo.Contracts.Common.Auth;
using FluentValidation;

namespace HomeDeskGo.Contracts.Contracts.Auth;

public sealed class DeletePasskeyRequest
{
    public string CredentialId { get; set; } = string.Empty;
    public TwoFactorManagementRequest Proof { get; set; } = new();
}

public sealed class DeletePasskeyRequestValidator : AbstractValidator<DeletePasskeyRequest>
{
    public DeletePasskeyRequestValidator()
    {
        RuleFor(x => x.CredentialId).NotEmpty().MaximumLength(PasskeyLimits.MaximumEncodedCredentialIdLength);
        RuleFor(x => x.Proof).NotNull().SetValidator(new TwoFactorManagementRequestValidator());
    }
}
