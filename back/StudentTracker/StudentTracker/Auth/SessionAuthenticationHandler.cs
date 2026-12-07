using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using StudentTracker.Services;

namespace StudentTracker.Auth;

public sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AuthService authService)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SessionBearer";
    public const string FullNameClaimType = "full_name";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = ExtractBearerToken(Request.Headers.Authorization);
        if (string.IsNullOrEmpty(token))
        {
            return AuthenticateResult.NoResult();
        }

        var validated = await authService.ValidateSessionAsync(token, Context.RequestAborted);
        if (validated is null)
        {
            return AuthenticateResult.Fail("Invalid or expired session token.");
        }

        if (validated.ShouldRefresh)
        {
            Response.Headers["X-Token-Refresh-Recommended"] = "true";
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, validated.User.Id.ToString()),
            new Claim(ClaimTypes.Name, validated.User.Username),
            new Claim(ClaimTypes.Email, validated.User.Email),
            new Claim(FullNameClaimType, validated.User.FullName)
        };

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);

        return AuthenticateResult.Success(ticket);
    }

    public static string? ExtractBearerToken(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader))
        {
            return null;
        }

        const string prefix = "Bearer ";
        return authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? authorizationHeader[prefix.Length..].Trim()
            : null;
    }
}
