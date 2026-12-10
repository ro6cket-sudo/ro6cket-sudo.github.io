using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Services;

public sealed partial class ProjectQueries(
    TrackerDb db,
    ProjectPolicy policy,
    AttachmentService attachments,
    TimeProvider time
)
{
    public async Task<IReadOnlyList<ProjectListItemDto>> ProjectsOf(Guid actor, CancellationToken ct)
    {
        var data = await db.Memberships
            .AsNoTracking()
            .Where(m => m.UserId == actor && m.LeftAt == null)
            .Join(db.Projects, m => m.ProjectId, p => p.Id, (m, p) => new
            {
                p.Id, p.Name, p.Description, p.SoftwareVersion, p.GitRemoteUrl, Roles = m.RoleAssignments.Select(r => r.Role).ToList(),
                Leader = m.Id == p.LeaderMembershipId,
                Open = db.Tickets.Count(t => t.ProjectId == p.Id && t.Status != TicketStatus.Closed),
                MembersCount = db.Memberships.Count(x => x.ProjectId == p.Id && x.LeftAt == null),
                TotalTicketsCount = db.Tickets.Count(t => t.ProjectId == p.Id)
            }).OrderBy(p => p.Name).ToListAsync(ct);
        return data.Select(p => new ProjectListItemDto(p.Id, p.Name, p.Description, p.SoftwareVersion, p.GitRemoteUrl,
            DisplayRoles(p.Roles, p.Leader), p.Open, p.MembersCount, p.TotalTicketsCount)).ToList();
    }

    public async Task<ProjectDetailsDto> Project(Guid actor, Guid id, CancellationToken ct)
    {
        var project = await policy.Load(id, ct);
        policy.RequireMembership(actor, project);
        return ProjectDetails(project, await db.Tickets.CountAsync(t => t.ProjectId == id, ct));
    }

    public async Task<IReadOnlyList<ProjectMemberDto>> Members(Guid actor, Guid id, CancellationToken ct)
    {
        var project = await policy.Load(id, ct);
        policy.RequireMembership(actor, project);
        var counts = await db.Tickets.Where(t => t.ProjectId == id && t.AssigneeMembershipId != null
                && t.Status == TicketStatus.InProgress)
            .GroupBy(t => t.AssigneeMembershipId!.Value).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return project.Members.Where(m => m.LeftAt is null).OrderByDescending(m => m.Id == project.LeaderMembershipId)
            .ThenBy(m => m.User.FullName)
            .Select(m => new ProjectMemberDto(m.UserId, m.User.Username, m.User.FullName,
                m.User.Email, DisplayRoles(m.Roles, m.Id == project.LeaderMembershipId), counts.GetValueOrDefault(m.Id), m.JoinedAt)).ToList();
    }

    public async Task<IReadOnlyList<ProjectInviteDto>> Invitations(
        Guid actor,
        Guid? projectId,
        CancellationToken ct
    )
    {
        var now = time.GetUtcNow().UtcDateTime;
        var query = db.Invitations.AsNoTracking().Include(i => i.Project).Include(i => i.Recipient)
            .Include(i => i.Sender).AsQueryable();
        if (projectId is Guid project)
        {
            policy.RequireLeader(actor, await policy.Load(project, ct));
            query = query.Where(i => i.ProjectId == project);
        }
        else
            query = query.Where(i => i.RecipientId == actor && i.Status == InvitationStatus.Pending && i.ExpiresAt > now);
        return (await query.OrderByDescending(i => i.SentAt).ToListAsync(ct)).Select(i => InviteDetails(i, now)).ToList();
    }

    public async Task<TicketPageDto> Tickets(
        Guid actor,
        Guid projectId,
        TicketFilters filters,
        bool paginated,
        CancellationToken ct
    )
    {
        policy.RequireMembership(actor, await policy.Load(projectId, ct));
        var query = db.Tickets.AsNoTracking()
            .Include(t => t.Reporter)
            .Include(t => t.Assignee).ThenInclude(m => m!.User)
            .Where(t => t.ProjectId == projectId);
        if (filters.Status is TicketStatus status)
            query = query.Where(t => t.Status == status);
        if (filters.Priority is TicketPriority priority)
            query = query.Where(t => t.Priority == priority);
        if (!string.IsNullOrWhiteSpace(filters.Q))
        {
            var term = filters.Q.Trim().TrimStart('#').ToUpperInvariant();
            if (term.StartsWith("BUG-", StringComparison.Ordinal))
                term = term[4..];
            var pattern = "%" + term.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
            query = query.Where(t => EF.Functions.Like(t.TitleSearch, pattern) || EF.Functions.Like(t.Number.ToString(), pattern));
        }
        if (!string.IsNullOrEmpty(filters.Assignee) && filters.Assignee != "all")
        {
            query = filters.Assignee switch
            {
                "me" => query.Where(t => t.Assignee != null && t.Assignee.UserId == actor),
                "unassigned" => query.Where(t => t.AssigneeMembershipId == null),
                _ when Guid.TryParse(filters.Assignee, out var assignee) =>
                    query.Where(t => t.Assignee != null && t.Assignee.UserId == assignee),
                _ => throw TrackerRules.Invalid("Неверный фильтр исполнителя.")
            };
        }
        var today = TrackerRules.Today(time.GetUtcNow().UtcDateTime);
        query = filters.Deadline switch
        {
            null or "" or "all" => query,
            "overdue" => query.Where(t => t.DueDate < today && t.Status != TicketStatus.Closed),
            "today" => query.Where(t => t.DueDate == today),
            "none" => query.Where(t => t.DueDate == null),
            "range" when (filters.From is not null || filters.To is not null)
                && !(filters.From > filters.To) => query.Where(t => t.DueDate != null
                    && (filters.From == null || t.DueDate >= filters.From) && (filters.To == null || t.DueDate <= filters.To)),
            _ => throw TrackerRules.Invalid("Неверный фильтр дедлайна.")
        };
        var ascending = filters.Direction switch
        {
            "asc" => true,
            "desc" or null or "" => false,
            _ => throw TrackerRules.Invalid("Неверное направление сортировки.")
        };
        var ordered = filters.Sort switch
        {
            null or "" or "id" => ascending ? query.OrderBy(t => t.Number) : query.OrderByDescending(t => t.Number),
            "priority" => (ascending ? query.OrderBy(t => t.Priority) : query.OrderByDescending(t => t.Priority))
                .ThenByDescending(t => t.Number),
            "deadline" => (ascending
                ? query.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate)
                : query.OrderBy(t => t.DueDate == null).ThenByDescending(t => t.DueDate)).ThenByDescending(t => t.Number),
            _ => throw TrackerRules.Invalid("Неверное поле сортировки.")
        };
        const int pageSize = 4;
        var page = filters.Page ?? 1;
        if (page is < 1 or > int.MaxValue / pageSize)
            throw TrackerRules.Invalid("Неверный номер страницы.");
        var total = await query.CountAsync(ct);
        var rows = await (paginated ? ordered.Skip((page - 1) * pageSize).Take(pageSize) : ordered).ToListAsync(ct);
        return new TicketPageDto(rows.Select(TicketRow).ToList(), page, pageSize, total);
    }

    public async Task<TicketDetailsDto> Card(Guid actor, Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var ticket = await db.Tickets
            .AsNoTracking()
            .Include(t => t.Assignee)
            .ThenInclude(m => m!.User)
            .Include(t => t.Reporter).Include(t => t.Submissions).ThenInclude(a => a.Decision)
            .SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw TrackerRules.Missing("Тикет не найден.");
        policy.RequireMembership(actor, await policy.Load(ticket.ProjectId, ct));

        var comments = await db.Comments
            .AsNoTracking()
            .Include(c => c.Author)
            .Include(c => c.Mentions)
            .Where(c => c.TicketId == id)
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .ToListAsync(ct);
        var commentIds = comments.Select(c => c.Id).ToArray();
        var submissionIds = ticket.Submissions.Select(s => s.Id).ToArray();
        var decisionIds = ticket.Submissions.Where(s => s.Decision is not null).Select(s => s.Decision!.Id).ToArray();
        var files = await db.Attachments.AsNoTracking().Where(f => f.TicketId == id
            || f.CommentId != null && commentIds.Contains(f.CommentId.Value)
            || f.SubmissionId != null && submissionIds.Contains(f.SubmissionId.Value)
            || f.ReviewDecisionId != null && decisionIds.Contains(f.ReviewDecisionId.Value))
            .OrderBy(f => f.FileName).ThenBy(f => f.Id).ToListAsync(ct);

        List<FileInfoDto> For(Func<Attachment, bool> predicate) => files.Where(predicate).Select(AttachmentService.ToDto).ToList();
        return CardDetails(ticket, For(f => f.TicketId == id),
            comments.Select(c => CommentDetails(c, For(f => f.CommentId == c.Id))).ToList(),
            await HistoryRows(id, ct),
            ticket.Submissions.OrderBy(s => s.AttemptNo).Select(s => SubmissionDetails(s, For(f => f.SubmissionId == s.Id),
                s.Decision is null ? [] : For(f => f.ReviewDecisionId == s.Decision.Id))).ToList());
    }

    public async Task<List<TicketHistoryItemDto>> History(Guid actor, Guid id, CancellationToken ct)
    {
        var project = await db.Tickets
            .Where(t => t.Id == id)
            .Select(t => (Guid?)t.ProjectId)
            .SingleOrDefaultAsync(ct)
            ?? throw TrackerRules.Missing("Тикет не найден.");
        policy.RequireMembership(actor, await policy.Load(project, ct));
        return await HistoryRows(id, ct);
    }

    public Task<FilesDownload> Attachment(Guid actor, Guid id, CancellationToken ct) =>
        attachments.Download(actor, id, ct);

    private async Task<List<TicketHistoryItemDto>> HistoryRows(Guid id, CancellationToken ct) =>
        (await db.History.AsNoTracking().Where(e => e.TicketId == id).OrderBy(e => e.OccurredAt)
            .ThenBy(e => e.Id).ToListAsync(ct)).Select(HistoryEntry).ToList();

    public static ProjectDetailsDto ProjectDetails(Project p, int tickets)
    {
        var lead = p.Members.Single(m => m.Id == p.LeaderMembershipId).User;
        return new ProjectDetailsDto(p.Id, p.Name, p.Description, p.SoftwareVersion, p.GitRemoteUrl,
            lead.Id, lead.FullName, p.CreatedAt, tickets, p.Members.Count(m => m.LeftAt is null), p.Version);
    }

    public static ProjectInviteDto InviteDetails(Invitation i, DateTime now) =>
        new(i.Id, i.ProjectId, i.Project.Name, i.Sender.FullName, i.Recipient.Email, i.Roles.ToList(), i.ExpiresAt,
            i.Status == InvitationStatus.Pending && !i.IsActive(now) ? nameof(InvitationStatus.Expired) : i.Status.ToString(),
            i.SentAt, i.Recipient.Username);

    public static TicketDetailsDto CardDetails(
        Ticket t,
        IReadOnlyList<FileInfoDto> files,
        List<TicketCommentDto> comments,
        List<TicketHistoryItemDto> history,
        IReadOnlyList<SubmissionResult> submissions
    ) =>
        new(t.Id, t.ProjectId, t.Number, t.Title, t.Steps, t.Status, t.Priority, t.FoundVersion,
            t.ReporterId, t.Reporter.FullName, t.Assignee?.UserId, t.Assignee?.User?.FullName, t.DueDate,
            files.Select(f => f.FileName).ToList(), comments, history, t.CreatedAt, t.Actual, t.Expected, t.DeadlineSetById,
            t.Version, t.CanonicalOriginalId, submissions.SingleOrDefault(s => s.State == SubmissionState.Pending)?.Id,
            submissions.SingleOrDefault(s => s.State == SubmissionState.Accepted)?.Id, submissions, files);

    public static TicketHistoryItemDto HistoryEntry(AuditEvent e) => new(e.Id, e.Action, e.ActorName, e.OccurredAt,
        e.Reason, e.ActorId, e.ActorKind.ToString(), e.RelatedAttemptId, e.OldValue, e.NewValue);

    public static TicketCommentDto CommentDetails(Comment c, IReadOnlyList<FileInfoDto> files) =>
        new(c.Id, c.AuthorId, c.Author.FullName, c.Text, files.Select(f => f.FileName).ToList(), c.CreatedAt,
            c.Mentions.Select(m => m.UserId).Order().ToList(), files);

    public static SubmissionResult SubmissionDetails(
        Submission s,
        IReadOnlyList<FileInfoDto> files,
        IReadOnlyList<FileInfoDto> reviewFiles
    ) =>
        new(s.Id, s.AttemptNo, s.AuthorId, s.SubmittedAt, s.Kind, s.State, s.Reason, s.Release, s.ChangeUrl,
            s.SelectedDuplicateId, s.Decision is null ? null : ReviewDetails(s.Decision, reviewFiles), files,
            s.CancelReason, s.CancelledAt);

    public static ReviewResult ReviewDetails(ReviewDecision d, IReadOnlyList<FileInfoDto> files) =>
        new(d.Id, d.SubmissionId, d.Accepted, d.Remark, d.ReviewerId, d.DecidedAt, files);

    public static HashSet<string> Mentions(string text) => Nicknames().Matches(text)
        .Select(m => m.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static TicketListItemDto TicketRow(Ticket t) => new(t.Id, t.Number, t.Title, t.Status, t.Priority, t.Assignee?.UserId,
        t.Assignee?.User.FullName, t.DueDate, t.FoundVersion, t.CreatedAt, t.Version, t.ReporterId, t.Reporter.FullName);

    private static List<string> DisplayRoles(IEnumerable<ProjectRole> roles, bool isLeader)
    {
        var result = roles.Order().Select(role => role.ToString()).ToList();
        if (isLeader)
            result.Insert(0, "Leader");
        return result;
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}_.-])@([\p{L}\p{N}_]+(?:[.-][\p{L}\p{N}_]+)*)")]
    private static partial Regex Nicknames();
}
