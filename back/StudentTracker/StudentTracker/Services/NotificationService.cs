using System.Text.Json;
using StudentTracker.Data;
using StudentTracker.Models;

namespace StudentTracker.Services;

public sealed class NotificationService(TrackerDb db)
{
    public AuditEvent Record(UserAccount actor, Project project, DateTime now, string action, string? reason = null,
        Ticket? ticket = null, Submission? submission = null, object? before = null, object? after = null)
    {
        var entry = new AuditEvent
        {
            ProjectId = project.Id, ActorId = actor.Id, ActorName = actor.FullName, TicketId = ticket?.Id,
            RelatedAttemptId = submission?.Id, Action = action, Reason = reason, OccurredAt = now,
            OldValue = Encode(before), NewValue = Encode(after)
        };
        db.History.Add(entry);
        return entry;
    }

    private static string? Encode(object? value) => value is null ? null : JsonSerializer.Serialize(value, TrackerJson.Options);
}
