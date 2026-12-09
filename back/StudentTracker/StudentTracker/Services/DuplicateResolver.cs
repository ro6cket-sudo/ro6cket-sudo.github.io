using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;

namespace StudentTracker.Services;

public sealed class DuplicateResolver(TrackerDb db, NotificationService events)
{
    public async Task<Ticket> ResolveOriginal(
        Guid projectId,
        Guid reviewedTicketId,
        Guid candidate,
        CancellationToken ct
    )
    {
        var visited = new HashSet<Guid> { reviewedTicketId };
        while (visited.Add(candidate))
        {
            var original = await db.Tickets
                .SingleOrDefaultAsync(t => t.Id == candidate && t.ProjectId == projectId, ct)
                ?? throw TrackerRules.Conflict("Исходный тикет отсутствует в проекте.");
            if (original.CanonicalOriginalId is not Guid next)
                return original;
            candidate = next;
        }
        throw TrackerRules.Conflict("Подтверждение дубликата создаёт циклическую ссылку.");
    }

    public async Task<Ticket> AcceptAndNormalize(
        UserAccount actor,
        Project project,
        Ticket ticket,
        Submission attempt,
        ReviewDecision decision,
        DateTime now,
        CancellationToken ct
    )
    {
        var original = await ResolveOriginal(project.Id, ticket.Id, attempt.SelectedDuplicateId!.Value, ct);
        ticket.Accept(attempt, decision, original.Id);
        var incoming = await db.Tickets
            .Where(t => t.ProjectId == project.Id && t.CanonicalOriginalId == ticket.Id)
            .ToListAsync(ct);
        foreach (var duplicate in incoming)
        {
            duplicate.NormalizeOriginal(original.Id);
            events.Record(actor, project, now, "Нормализована ссылка на исходный тикет",
                ticket: duplicate, before: new { CanonicalId = ticket.Id, ticket.Number, ticket.Title },
                after: new { CanonicalId = original.Id, original.Number, original.Title });
        }
        return original;
    }

    public async Task ValidateCandidate(Guid project, Guid ticket, Guid candidate, CancellationToken ct)
    {
        if (candidate == ticket || !await db.Tickets.AnyAsync(t => t.ProjectId == project && t.Id == candidate, ct))
            throw TrackerRules.Invalid("Выберите другой тикет того же проекта.");
    }
}
