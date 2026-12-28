using HomeDeskGo.Contracts.Common.Validation;
using FluentValidation;

namespace HomeDeskGo.Contracts.Contracts.Users;

public class ForgotPasswordRequest
{
    public string Email { get; set; } = default!;
}

public class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator()
    {
        RuleFor(p => p.Email)
            .Must(TextValue.IsValid).WithMessage("Email must contain valid Unicode text without null characters.")
            .NotEmpty().WithMessage("Email is required")
            .EmailAddress().WithMessage("Invalid email format");
    }
}
