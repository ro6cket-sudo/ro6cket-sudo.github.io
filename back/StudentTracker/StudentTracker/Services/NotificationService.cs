using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;

namespace StudentTracker.Services;

public sealed class NotificationService(TrackerDb db, TimeProvider time)
{
    public AuditEvent Record(
        UserAccount actor,
        Project project,
        DateTime now,
        string action,
        string? reason = null,
        Ticket? ticket = null,
        Submission? submission = null,
        object? before = null,
        object? after = null
    )
    {
        var entry = new AuditEvent
        {
            ProjectId = project.Id,
            ActorId = actor.Id,
            ActorName = actor.FullName,
            TicketId = ticket?.Id,
            RelatedAttemptId = submission?.Id,
            Action = action,
            Reason = reason,
            OccurredAt = now,
            OldValue = Encode(before),
            NewValue = Encode(after)
        };
        db.History.Add(entry);
        return entry;
    }

    public void Notify(
        AuditEvent entry,
        Project project,
        IEnumerable<Guid> recipients,
        string text,
        Invitation? invitation = null,
        string? email = null
    )
    {
        foreach (var recipient in recipients.Distinct().Where(id => id != entry.ActorId))
        {
            var notification = new Notification
            {
                RecipientId = recipient,
                EventId = entry.Id,
                ProjectId = project.Id,
                TicketId = entry.TicketId,
                InvitationId = invitation?.Id,
                ProjectName = project.Name,
                Text = text,
                CreatedAt = entry.OccurredAt
            };
            db.Notifications.Add(notification);
            if (email is not null)
            {
                db.EmailDeliveries.Add(new EmailDelivery
                {
                    NotificationId = notification.Id,
                    Address = email,
                    Subject = $"Приглашение в проект {project.Name}",
                    Body = text,
                    CreatedAt = entry.OccurredAt
                });
            }
        }
    }

    public void RecordInviteExpiry(Invitation invitation, DateTime now)
    {
        db.History.Add(new AuditEvent
        {
            ProjectId = invitation.ProjectId,
            ActorKind = ActorKind.System,
            ActorName = "Система",
            Action = "Истекло приглашение",
            OccurredAt = now,
            OldValue = Encode(new { invitation.Id, Status = InvitationStatus.Pending }),
            NewValue = Encode(new { invitation.Id, invitation.Status, invitation.ExpiresAt })
        });
    }

    public Task<List<Notification>> List(Guid actor, CancellationToken ct) => db.Notifications.AsNoTracking()
        .Where(x => x.RecipientId == actor)
        .OrderByDescending(x => x.CreatedAt)
        .ThenBy(x => x.Id)
        .ToListAsync(ct);

    public async Task MarkRead(Guid actor, Guid id, DateTime now, CancellationToken ct)
    {
        var notification = await db.Notifications
            .SingleOrDefaultAsync(n => n.Id == id && n.RecipientId == actor, ct)
            ?? throw TrackerRules.Missing("Уведомление не найдено.");
        notification.MarkRead(now);
    }

    public async Task<bool> DeliverPending(IEmailGateway gateway, ILogger logger, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var deliveries = await db.EmailDeliveries.FromSqlInterpolated(
            $"""
            SELECT * FROM "EmailDeliveries"
            WHERE "State" = {(int)DeliveryState.Pending}
               OR ("State" = {(int)DeliveryState.Failed} AND "NextAttemptAt" <= {now})
            ORDER BY "CreatedAt", "Id"
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        var delivery = deliveries.SingleOrDefault();
        if (delivery is null)
            return false;
        try
        {
            await gateway.Send(delivery.Address, delivery.Subject, delivery.Body, ct);
            delivery.MarkDelivered(time.GetUtcNow().UtcDateTime);
        }
        catch (Exception ex) when (ex is SmtpException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            logger.LogWarning("Invitation email {DeliveryId} failed ({FailureType}).", delivery.Id, ex.GetType().Name);
            delivery.MarkFailed(ex.GetType().Name, time.GetUtcNow().UtcDateTime);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static string? Encode(object? value) =>
        value is null ? null : JsonSerializer.Serialize(value, TrackerJson.Options);
}

public interface IEmailGateway
{
    Task Send(string address, string subject, string body, CancellationToken ct);
}

public sealed class SmtpEmailGateway(IConfiguration config) : IEmailGateway
{
    public async Task Send(string address, string subject, string body, CancellationToken ct)
    {
        var host = config["Email:Host"];
        var pickup = config["Email:PickupDirectory"];
        var from = config["Email:From"] ?? throw new InvalidOperationException("Email sender is not configured.");
        using var message = new MailMessage(from, address, subject, body);
        using var smtp = new SmtpClient();
        if (!string.IsNullOrWhiteSpace(pickup))
        {
            smtp.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            smtp.PickupDirectoryLocation = Path.GetFullPath(pickup);
        }
        else
        {
            smtp.Host = host ?? throw new InvalidOperationException("SMTP host is not configured.");
            smtp.Port = config.GetValue("Email:Port", 587);
            smtp.EnableSsl = config.GetValue("Email:EnableSsl", true);
            if (config["Email:Username"] is { } username)
                smtp.Credentials = new NetworkCredential(username, config["Email:Password"]);
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            await smtp.SendMailAsync(message, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SmtpException("Email delivery timed out.");
        }
    }
}

public sealed class EmailDeliveryWorker(
    IServiceScopeFactory scopes,
    ILogger<EmailDeliveryWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        var ticksUntilExpiry = 0;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                if (ticksUntilExpiry-- <= 0)
                {
                    await using var lifecycleScope = scopes.CreateAsyncScope();
                    await lifecycleScope.ServiceProvider.GetRequiredService<ProjectService>().ExpireInvitations(stoppingToken);
                    ticksUntilExpiry = 15;
                }
                for (int i = 0; i < 20; i++)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var service = scope.ServiceProvider.GetRequiredService<NotificationService>();
                    if (!await service.DeliverPending(scope.ServiceProvider.GetRequiredService<IEmailGateway>(), logger, stoppingToken))
                        break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Unable to process invitation email outbox.");
            }
        }
    }
}
