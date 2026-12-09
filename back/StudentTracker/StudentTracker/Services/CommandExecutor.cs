using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;

namespace StudentTracker.Services;

public static class TrackerJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
}

public sealed class CommandExecutor(TrackerDb db, TimeProvider time)
{
    private Guid? projectId;
    private bool requiresMembership;

    public void ScopeReplay(Guid id, bool requireMembership = true)
    {
        projectId = id;
        requiresMembership = requireMembership;
    }

    public async Task<T> Run<T>(
        Guid actor,
        string operation,
        object? input,
        string? key,
        Func<DateTime, Task<T>> action,
        CancellationToken ct
    )
    {
        if (key is { Length: > 160 } || key is not null && string.IsNullOrWhiteSpace(key))
            throw TrackerRules.Invalid("Некорректный Idempotency-Key.");

        projectId = null;
        requiresMembership = false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // All app writers acquire the same lock before reading state. The first implementation favors
        // consistent cross-aggregate commands and replay over parallel writes to independent projects.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(314678219)", ct);

        string? fingerprint = null;
        if (key is not null)
        {
            fingerprint = Fingerprint(new { operation, input });
            var prior = await db.CommandReceipts.FindAsync([actor, key], ct);
            if (prior is not null)
            {
                if (prior.Fingerprint != fingerprint)
                    throw TrackerRules.Conflict("Ключ повтора уже использован для другой команды.");
                if (prior.Result == "null")
                    throw TrackerRules.Missing("Проект удалён.");
                if (prior.RequiresMembership && !await db.Memberships.AnyAsync(m => m.ProjectId == prior.ProjectId
                    && m.UserId == actor && m.LeftAt == null, ct))
                    throw TrackerRules.Denied("Необходимо действующее участие в проекте.");
                return JsonSerializer.Deserialize<T>(prior.Result, TrackerJson.Options)!;
            }
        }

        var utc = time.GetUtcNow().UtcDateTime;
        var result = await action(utc.AddTicks(-(utc.Ticks % 10)));

        if (key is not null)
        {
            db.CommandReceipts.Add(new CommandReceipt
            {
                ActorId = actor,
                Key = key,
                Fingerprint = fingerprint!,
                ProjectId = projectId,
                RequiresMembership = requiresMembership,
                Result = JsonSerializer.Serialize(result, TrackerJson.Options)
            });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return result;
    }

    public static string Fingerprint(object? value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, TrackerJson.Options)));
}
