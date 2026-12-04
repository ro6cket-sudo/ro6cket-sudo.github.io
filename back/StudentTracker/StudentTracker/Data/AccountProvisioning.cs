using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Models;
using StudentTracker.Services;

namespace StudentTracker.Data;

public static class AccountProvisioning
{
    public static async Task Provision(TrackerDb db, IPasswordHasher<UserAccount> hasher, IConfiguration config,
        CancellationToken ct)
    {
        var accounts = config.GetSection("ProvisionedAccounts").Get<ConfiguredAccount[]>() ?? [];
        foreach (var account in accounts)
        {
            var username = TrackerRules.Text(account.Username, "Никнейм", 80).ToLowerInvariant();
            if (username.Contains('@') || username.Any(char.IsWhiteSpace))
                throw new InvalidOperationException("Configured usernames cannot contain @ or whitespace.");
            var email = TrackerRules.Email(account.Email);
            if (await db.Accounts.AnyAsync(a => a.Username == username && a.Email == email, ct))
                continue;
            if (string.IsNullOrWhiteSpace(account.Password) || account.Password.Length < 12)
                throw new InvalidOperationException("A configured account requires a password with at least 12 characters.");
            var user = new UserAccount { Id = Guid.NewGuid(), Username = username, Email = email,
                FullName = TrackerRules.Text(account.FullName, "Имя", 120) };
            user.PasswordHash = hasher.HashPassword(user, account.Password);
            db.Accounts.Add(user);
        }
        await db.SaveChangesAsync(ct);
    }

    private sealed record ConfiguredAccount(string Username, string Email, string FullName, string Password);
}
