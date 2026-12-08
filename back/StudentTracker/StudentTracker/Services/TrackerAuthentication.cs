using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StudentTracker.Data;
using StudentTracker.Models;

namespace StudentTracker.Services;

public interface ICredentialVerifier
{
    bool Verify(UserAccount account, string password);
}

public sealed class PasswordCredentialVerifier(IPasswordHasher<UserAccount> hasher) : ICredentialVerifier
{
    public bool Verify(UserAccount account, string password) =>
        account.PasswordHash is not null &&
        hasher.VerifyHashedPassword(account, account.PasswordHash, password) != PasswordVerificationResult.Failed;
}

public sealed class TrackerAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    TrackerDb db, ICredentialVerifier verifier, IWebHostEnvironment environment)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "TrackerBasic";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            || !header.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();
        if (!Request.IsHttps && !(environment.IsDevelopment() && IsLoopback(Context.Connection.RemoteIpAddress)))
            return AuthenticateResult.Fail("HTTPS is required.");

        string credentials;
        try
        {
            credentials = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter ?? ""));
        }
        catch (FormatException)
        {
            return AuthenticateResult.Fail("Invalid credentials.");
        }

        var delimiter = credentials.IndexOf(':');
        if (delimiter < 1 || credentials.Length > 4096)
            return AuthenticateResult.Fail("Invalid credentials.");
        var handle = credentials[..delimiter].Trim().ToLowerInvariant();
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(
            a => a.Username == handle || a.Email == handle, Context.RequestAborted);
        if (account is null || !verifier.Verify(account, credentials[(delimiter + 1)..]))
            return AuthenticateResult.Fail("Invalid credentials.");

        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()), new Claim(ClaimTypes.Name, account.FullName) };
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = """Basic realm="StudentTracker", charset="UTF-8" """.TrimEnd();
        return base.HandleChallengeAsync(properties);
    }

    private static bool IsLoopback(System.Net.IPAddress? address) => address is not null
        && System.Net.IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
}
