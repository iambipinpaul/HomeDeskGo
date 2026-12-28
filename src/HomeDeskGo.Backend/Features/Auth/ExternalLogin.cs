using System.Text.Json.Serialization;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Contracts.Auth;
using Microsoft.AspNetCore.Identity;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class ExternalAuth
{
    public class GoogleAuthClient
    {
        public class GoogleTokens
        {
            [JsonPropertyName("access_token")] public string AccessToken { get; set; } = string.Empty;
            [JsonPropertyName("id_token")] public string IdToken { get; set; } = string.Empty;
        }

        public class GoogleUserInfo
        {
            [JsonPropertyName("email")] public string Email { get; set; } = string.Empty;
            [JsonPropertyName("verified_email")] public bool VerifiedEmail { get; set; }
        }

        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<GoogleAuthClient> _logger;

        public GoogleAuthClient(HttpClient httpClient, IConfiguration configuration, ILogger<GoogleAuthClient> logger)
        {
            _httpClient = httpClient;
            _configuration = configuration;
            _logger = logger;
        }

        public async Task<GoogleTokens?> ExchangeCodeForTokensAsync(string code, string codeVerifier, CancellationToken cancellationToken = default)
        {
            if (codeVerifier.Length is < 43 or > 128 || !codeVerifier.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                return null;
            string? clientId = _configuration["Authentication:Google:ClientId"];
            string? clientSecret = _configuration["Authentication:Google:ClientSecret"];
            AppUrls urls = _configuration.GetSection(AppUrls.SectionName).Get<AppUrls>() ?? new AppUrls();
            string redirectUri = urls.GetGoogleRedirectUri().AbsoluteUri;

            var tokenRequestParams = new Dictionary<string, string?>
            {
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["code"] = code,
                ["grant_type"] = "authorization_code",
                ["redirect_uri"] = redirectUri,
                ["code_verifier"] = codeVerifier
            };

            HttpResponseMessage response = await _httpClient.PostAsync(
                "https://oauth2.googleapis.com/token",
                new FormUrlEncodedContent(tokenRequestParams!), cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Error exchanging code for tokens: {StatusCode} {ReasonPhrase}",
                    response.StatusCode, response.ReasonPhrase);
                return null;
            }

            return await response.Content.ReadFromJsonAsync<GoogleTokens>(cancellationToken);
        }

        public async Task<GoogleUserInfo?> GetUserInfoAsync(string accessToken, CancellationToken cancellationToken = default)
        {
            var requestMessage =
                new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v2/userinfo");
            requestMessage.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

            HttpResponseMessage response = await _httpClient.SendAsync(requestMessage, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadFromJsonAsync<GoogleUserInfo>(cancellationToken);
        }
    }

    internal sealed class Handler(
        TwoFactorService twoFactor,
        UserManager<ApplicationUser> userManager,
        GoogleAuthClient googleAuthClient, TimeProvider clock) : IScopedHandler
    {
        public async Task<Response<GoogleAccountProof>> VerifyCodeAsync(
            string code, string codeVerifier,
            CancellationToken cancellationToken)
        {
            // Get the auth info using the code
            GoogleAuthClient.GoogleTokens? tokens = await googleAuthClient.ExchangeCodeForTokensAsync(code, codeVerifier, cancellationToken);

            if (tokens == null)
            {
                return Response<GoogleAccountProof>.Unauthorized("Invalid token");
            }

            // Get user info from Google
            GoogleAuthClient.GoogleUserInfo? userInfo = await googleAuthClient.GetUserInfoAsync(tokens.AccessToken, cancellationToken);
            if (userInfo is null || !userInfo.VerifiedEmail || string.IsNullOrWhiteSpace(userInfo.Email))
            {
                return Response<GoogleAccountProof>.Unauthorized("Invalid user info");
            }

            long authenticatedAt = clock.GetUtcNow().ToUnixTimeSeconds();
            ApplicationUser? user = await userManager.FindByEmailAsync(userInfo.Email);
            if (user is null || !await twoFactor.EligibleAsync(user, cancellationToken))
                return Response<GoogleAccountProof>.Unauthorized("Unable to sign in.");

            return Response<GoogleAccountProof>.Success(new(userInfo.Email, authenticatedAt, user.Id, user.AuthenticationVersion));
        }

        public async Task<Response<LoginResponse>> RedeemAsync(GoogleAccountProof verified, CancellationToken cancellationToken)
        {
            // Older handoffs for unregistered addresses have no account binding.
            if (string.IsNullOrWhiteSpace(verified.UserId))
                return Response<LoginResponse>.Unauthorized("Unable to sign in.");

            return await twoFactor.ExternalLoginAsync(verified.UserId, string.Empty, cancellationToken,
                authenticatedAt: verified.AuthenticatedAt, verifiedEmail: verified.Email, expectedVersion: verified.AuthenticationVersion);
        }
    }

    public sealed class GoogleAuthRoute : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder app)
        {
            RouteGroupBuilder productGroup = app.MapGroup(ApiRoutes.ExternalAuth)
                .AddFluentValidationFilter();

            productGroup.MapPost($"/{RouteSegment.Google}", async (
                HttpContext context,
                GoogleAuthRequest request,
                GoogleOAuthFlow flow,
                HomeDeskGo.Backend.Common.Tenants.ITenantGetterService tenant) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                Response<LoginResponse> res = await flow.CompleteAsync(request, tenant.Tenant.Id ?? string.Empty, context.RequestAborted);
                return Results.Json(res, statusCode: res.StatusCode);
            }).AllowAnonymous().RequireRateLimiting("authentication");
        }
    }
}
