using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Services;

public enum AuthErrorKind
{
    Validation,
    Conflict,
    Unauthorized
}

public sealed record AuthResult(
    bool Succeeded,
    AuthResponse? Response = null,
    AuthErrorKind? ErrorKind = null,
    string? ErrorMessage = null
);

public sealed record ValidatedSession(
    UserAccount User,
    bool ShouldRefresh
);

public sealed class AuthService(
    TrackerDb db,
    IPasswordHasher<UserAccount> passwordHasher,
    IConfiguration configuration)
{
    private TimeSpan SessionTtl => TimeSpan.FromMinutes(
        Math.Max(1, configuration.GetValue("Auth:SessionTtlMinutes", 60)));

    private TimeSpan RefreshWindow
    {
        get
        {
            var ttl = SessionTtl;
            var configured = TimeSpan.FromMinutes(
                Math.Max(1, configuration.GetValue("Auth:RefreshWindowMinutes", 15)));
            return configured >= ttl ? TimeSpan.FromTicks(ttl.Ticks / 2) : configured;
        }
    }

    public async Task<AuthResult> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        var username = request.Username?.Trim() ?? string.Empty;
        var fullName = request.FullName?.Trim() ?? string.Empty;
        var email = request.Email?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;

        if (username.Length < 3 || username.Length > 50)
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Validation,
                ErrorMessage: "Имя пользователя должно содержать от 3 до 50 символов.");
        }

        if (string.IsNullOrWhiteSpace(fullName))
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Validation,
                ErrorMessage: "Укажите полное имя.");
        }

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || !email.Contains('.'))
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Validation,
                ErrorMessage: "Укажите корректный email.");
        }

        if (password.Length < 6)
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Validation,
                ErrorMessage: "Пароль должен содержать минимум 6 символов.");
        }

        var usernameLower = username.ToLowerInvariant();
        var emailLower = email.ToLowerInvariant();

        var conflict = await db.Accounts.AnyAsync(
            u => u.Username.ToLower() == usernameLower || u.Email.ToLower() == emailLower,
            ct);

        if (conflict)
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Conflict,
                ErrorMessage: "Пользователь с таким именем или email уже зарегистрирован.");
        }

        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            Username = usernameLower,
            FullName = fullName,
            Email = emailLower
        };
        user.PasswordHash = passwordHasher.HashPassword(user, password);

        var (rawToken, session) = CreateSession(user);

        db.Accounts.Add(user);
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);

        return new AuthResult(true, BuildResponse(rawToken, session.ExpiresAt, user));
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var login = request.Login?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;

        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrEmpty(password))
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Unauthorized,
                ErrorMessage: "Введите логин и пароль.");
        }

        var loginLower = login.ToLowerInvariant();
        var user = await db.Accounts.FirstOrDefaultAsync(
            u => u.Username.ToLower() == loginLower || u.Email.ToLower() == loginLower,
            ct);

        if (user is null || string.IsNullOrEmpty(user.PasswordHash))
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Unauthorized,
                ErrorMessage: "Неверный логин или пароль.");
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Unauthorized,
                ErrorMessage: "Неверный логин или пароль.");
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, password);
        }

        var (rawToken, session) = CreateSession(user);
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);

        return new AuthResult(true, BuildResponse(rawToken, session.ExpiresAt, user));
    }

    public async Task<AuthResult> RefreshAsync(string? rawToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Unauthorized,
                ErrorMessage: "Токен сессии отсутствует.");
        }

        var now = DateTime.UtcNow;
        var hash = HashToken(rawToken.Trim());

        var session = await db.Sessions
            .Include(s => s.User)
            .FirstOrDefaultAsync(s => s.TokenHash == hash, ct);

        if (session is null || session.RevokedAt is not null || session.ExpiresAt <= now)
        {
            return new AuthResult(false, ErrorKind: AuthErrorKind.Unauthorized,
                ErrorMessage: "Сессия недействительна или истекла.");
        }

        var nextToken = GenerateToken();
        session.TokenHash = HashToken(nextToken);
        session.LastRefreshedAt = now;
        session.ExpiresAt = now.Add(SessionTtl);

        await db.SaveChangesAsync(ct);

        return new AuthResult(true, BuildResponse(nextToken, session.ExpiresAt, session.User));
    }

    public async Task<bool> LogoutAsync(string? rawToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return false;
        }

        var hash = HashToken(rawToken.Trim());
        var session = await db.Sessions.FirstOrDefaultAsync(
            s => s.TokenHash == hash && s.RevokedAt == null,
            ct);

        if (session is null)
        {
            return false;
        }

        session.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ValidatedSession?> ValidateSessionAsync(string rawToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        var now = DateTime.UtcNow;
        var hash = HashToken(rawToken.Trim());

        var session = await db.Sessions
            .AsNoTracking()
            .Include(s => s.User)
            .FirstOrDefaultAsync(
                s => s.TokenHash == hash && s.RevokedAt == null && s.ExpiresAt > now,
                ct);

        if (session is null)
        {
            return null;
        }

        var remaining = session.ExpiresAt - now;
        var shouldRefresh = remaining <= RefreshWindow;
        return new ValidatedSession(session.User, shouldRefresh);
    }

    public async Task SeedDemoUsersAsync(CancellationToken ct = default)
    {
        var demoUsers = new[]
        {
            new UserAccount
            {
                Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                Username = "dmitry_lead",
                FullName = "Дмитрий Л.",
                Email = "dmitry.lead@edu.ru"
            },
            new UserAccount
            {
                Id = Guid.Parse("44444444-4444-4444-4444-444444444444"),
                Username = "alex_dev",
                FullName = "Алексей С.",
                Email = "alex.dev@edu.ru"
            },
            new UserAccount
            {
                Id = Guid.Parse("55555555-5555-5555-5555-555555555555"),
                Username = "tester_olga",
                FullName = "Ольга Т.",
                Email = "tester.olga@edu.ru"
            },
            new UserAccount
            {
                Id = Guid.Parse("66666666-6666-6666-6666-666666666666"),
                Username = "elena_dev",
                FullName = "Елена М.",
                Email = "elena.dev@edu.ru"
            }
        };

        var changed = false;
        foreach (var demo in demoUsers)
        {
            var existing = await db.Accounts.FirstOrDefaultAsync(
                u => u.Id == demo.Id || u.Username.ToLower() == demo.Username.ToLower(),
                ct);

            if (existing is null)
            {
                demo.PasswordHash = passwordHasher.HashPassword(demo, "demo1234");
                db.Accounts.Add(demo);
                changed = true;
            }
            else if (string.IsNullOrEmpty(existing.PasswordHash))
            {
                existing.PasswordHash = passwordHasher.HashPassword(existing, "demo1234");
                changed = true;
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private (string RawToken, UserSession Session) CreateSession(UserAccount user)
    {
        var now = DateTime.UtcNow;
        var rawToken = GenerateToken();
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = HashToken(rawToken),
            CreatedAt = now,
            ExpiresAt = now.Add(SessionTtl)
        };
        return (rawToken, session);
    }

    private AuthResponse BuildResponse(string rawToken, DateTime expiresAt, UserAccount user)
    {
        return new AuthResponse(
            Token: rawToken,
            ExpiresAt: expiresAt,
            RefreshBeforeSeconds: (int)Math.Ceiling(RefreshWindow.TotalSeconds),
            User: new UserProfileDto(user.Id, user.Username, user.FullName, user.Email)
        );
    }

    private static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static string HashToken(string rawToken)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hash);
    }
}
