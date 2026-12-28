using System.Text;
using HomeDeskGo.Contracts.Contracts.Auth;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;

namespace HomeDeskGo.UI.Web.Client.Features.Auth;

public partial class InitialEnrollment(IInitialEnrollmentApi api, AccountSecurityNavigationGuard navigationGuard) : ComponentBase, IAsyncDisposable
{
    [Parameter, EditorRequired] public TwoFactorChallengeResponse Challenge { get; set; } = default!;
    [Parameter, EditorRequired] public EventCallback OnReturn { get; set; }

    private readonly CancellationTokenSource lifetime = new();
    private readonly TwoFactorManagementRequest proof = new();
    private readonly TwoFactorRequest confirmation = new();
    private TwoFactorSetupResponse? setup;
    private IReadOnlyList<string>? codes;
    private IDisposable? registration;
    private bool busy;
    private bool codesSaved;
    private bool expired;
    private string? error;

    private string QrImage => "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(setup!.QrCodeSvg));
    private bool GuardNavigation => busy || (codes is not null && !codesSaved);
    private string? NavigationWarning => !GuardNavigation ? null : busy
        ? "Wait for authenticator setup to finish before leaving this page."
        : "Save your recovery codes and confirm you saved them before leaving this page.";

    protected override void OnInitialized() => registration = navigationGuard.Register(() => NavigationWarning);

    private void CheckNavigation(LocationChangingContext context)
    {
        if (NavigationWarning is not { } warning) return;
        context.PreventNavigation();
        error = warning;
    }

    private Task ReturnAsync() => GuardNavigation || lifetime.IsCancellationRequested
        ? Task.CompletedTask : OnReturn.InvokeAsync();

    private Task SendEmailAsync() => RunAsync(async ct =>
    {
        var request = new InitialEnrollmentRequest { ChallengeId = Challenge.Id };
        var result = await AuthApiErrors.CallAsync(() => api.RequestEmailAsync(request, ct), ct);
        if (result.IsError) ShowError(result.StatusCode, result.Message);
        else proof.EnrollmentEmailId = result.Data!.Id;
    });

    private Task SetupAsync() => RunAsync(async ct =>
    {
        if (Challenge.Enrollment == InitialEnrollmentProof.Password && string.IsNullOrWhiteSpace(proof.Password))
        {
            error = "Enter your current password.";
            return;
        }
        if (Challenge.Enrollment == InitialEnrollmentProof.Email &&
            (proof.EnrollmentEmailId is null || string.IsNullOrWhiteSpace(proof.Code)))
        {
            error = "Request a verification code and enter the code from your email.";
            return;
        }

        var request = new InitialEnrollmentRequest
        {
            ChallengeId = Challenge.Id,
            Proof = Challenge.Enrollment == InitialEnrollmentProof.PrimaryVerified ? null : proof
        };
        var result = await AuthApiErrors.CallAsync(() => api.SetupAsync(request, ct), ct);
        if (result.IsError) ShowError(result.StatusCode, result.Message);
        else
        {
            proof.EnrollmentEmailId = null;
            setup = result.Data!;
            confirmation.ChallengeId = setup.EnrollmentId;
        }
    });

    private Task ConfirmAsync() => RunAsync(async ct =>
    {
        if (string.IsNullOrWhiteSpace(confirmation.Code))
        {
            error = "Enter your six-digit authenticator code.";
            return;
        }
        var result = await AuthApiErrors.CallAsync(() => api.ConfirmAsync(confirmation, ct), ct);
        if (result.IsError) ShowError(result.StatusCode, result.Message);
        else
        {
            setup = null;
            confirmation.ChallengeId = string.Empty;
            codes = result.Data!.Codes;
        }
    });

    private void ShowError(int statusCode, string? message)
    {
        error = message;
        if (statusCode != 401) return;

        expired = true;
        setup = null;
        proof.EnrollmentEmailId = null;
        confirmation.ChallengeId = string.Empty;
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (busy || expired || codes is not null || lifetime.IsCancellationRequested) return;
        busy = true;
        error = null;
        try
        {
            await action(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            proof.Password = proof.Code = confirmation.Code = string.Empty;
            busy = false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        registration?.Dispose();
        await lifetime.CancelAsync();
        lifetime.Dispose();
        setup = null;
        codes = null;
        proof.Password = proof.Code = confirmation.Code = string.Empty;
    }
}
