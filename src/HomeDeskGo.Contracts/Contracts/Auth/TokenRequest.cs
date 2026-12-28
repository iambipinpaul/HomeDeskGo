using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Common.Validation;
using FluentValidation;

namespace HomeDeskGo.Contracts.Contracts.Auth;

public class TokenRequest
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public bool IsExternalLogin { get; set; } = false;
    public string? GoogleHandoff { get; set; }
    public string? GoogleBrowserNonce { get; set; }
}

public class TokenRequestValidator : AbstractValidator<TokenRequest>
{
    public TokenRequestValidator()
    {
        RuleFor(p => p.Email)
            .Cascade(CascadeMode.Stop)
            .Must(TextValue.IsValid).WithMessage("Email must contain valid Unicode text without null characters.")
            .NotEmpty()
            .EmailAddress()
            .WithMessage("Invalid Email Address.");

        RuleFor(p => p.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(PasswordLimits.MaximumLength)
            .When(p => !p.IsExternalLogin);
    }
}
