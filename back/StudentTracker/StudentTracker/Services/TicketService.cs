using System.Globalization;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Services;

public sealed class TicketService(
    TrackerDb db,
    ProjectPolicy policy,
    DuplicateResolver duplicates,
    AttachmentService attachments,
    NotificationService events,
    CommandExecutor commands
)
{
    public Task<TicketDetailsDto> Create(
        UserAccount actor,
        Guid projectId,
        CreateIssueRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"ticket.create/{projectId}", request, key, async now =>
        {
            var project = await policy.Load(projectId, ct);
            policy.RequireTester(actor.Id, project);
            commands.ScopeReplay(project.Id);
            var title = TrackerRules.Text(request.Title, "Название тикета", 120);
            var ticket = new Ticket
            {
                ProjectId = projectId,
                Number = project.AllocateTicketNumber(),
                CreatedAt = now,
                ReporterId = actor.Id,
                Reporter = actor,
                Title = title,
                TitleSearch = title.ToUpperInvariant(),
                Steps = TrackerRules.Text(request.ReproductionSteps, "Шаги воспроизведения", 10000),
                Actual = TrackerRules.Text(request.Actual, "Фактический результат", 4000),
                Expected = TrackerRules.Text(request.Expected, "Ожидаемый результат", 4000),
                FoundVersion = TrackerRules.Text(request.DiscoveryVersion ?? project.SoftwareVersion, "Версия обнаружения", 100)
            };
            var priority = request.Priority ?? TicketPriority.Medium;
            RequirePriority(priority);
            if (priority != TicketPriority.Medium)
                ticket.ChangePriority(priority);
            if (request.Deadline is not null)
                ticket.SetDeadline(ParseDeadline(request.Deadline, now), actor.Id);
            db.Tickets.Add(ticket);

            var files = attachments.Attach(actor.Id, new AttachmentOwner(TicketId: ticket.Id), request.Files);
            var entry = events.Record(actor, project, now, "Создан тикет", ticket: ticket, after: Snapshot(ticket));
            events.Notify(entry, project, [ProjectPolicy.Leader(project)], $"Создан тикет #{ticket.Number} «{ticket.Title}».");
            return ProjectQueries.CardDetails(ticket, files, [], [ProjectQueries.HistoryEntry(entry)], []);
        }, ct);

    public Task<CommandResult> Assign(
        UserAccount actor,
        Guid id,
        AssignTicketRequest request,
        string? key,
        CancellationToken ct
    ) =>
        Change(actor, id, "assign", request, request.Version, key, async (ticket, project, now) =>
        {
            policy.RequireTesterOrLeader(actor.Id, project);
            if (ticket.Status is not (TicketStatus.New or TicketStatus.InProgress))
                throw TrackerRules.Conflict("Назначение возможно только для нового тикета или тикета в работе.");
            if (request.AssigneeId is not Guid userId)
                throw TrackerRules.Invalid("Выберите разработчика. Снятие назначения выполняется при изменении состава.");
            var next = policy.ActiveTarget(project, userId);
            if (!next.Has(ProjectRole.Developer))
                throw TrackerRules.Invalid("Исполнитель должен быть действующим разработчиком проекта.");
            if (next.Id == ticket.AssigneeMembershipId)
                throw TrackerRules.Conflict("Этот разработчик уже назначен.");
            var reason = TrackerRules.Text(request.Reason, "Основание назначения", 4000);
            var previous = ticket.Assignee?.UserId;
            var old = Snapshot(ticket);
            ticket.Assign(next);
            var entry = events.Record(actor, project, now, "Назначен исполнитель", reason, ticket,
                before: old, after: Snapshot(ticket));
            var targets = previous is Guid user ? new[] { user, next.UserId } : [next.UserId];
            events.Notify(entry, project, targets, $"Изменено назначение тикета #{ticket.Number}. Основание: {reason}");
            return "Исполнитель назначен. Тикет остаётся в статусе «Новый».";
        }, ct);

    public Task<CommandResult> Take(
        UserAccount actor,
        Guid id,
        StartTicketRequest request,
        string? key,
        CancellationToken ct
    ) =>
        StartWork(actor, id, request, take: true, key, ct);

    public Task<CommandResult> Start(
        UserAccount actor,
        Guid id,
        StartTicketRequest request,
        string? key,
        CancellationToken ct
    ) =>
        StartWork(actor, id, request, take: false, key, ct);

    private Task<CommandResult> StartWork(
        UserAccount actor,
        Guid id,
        StartTicketRequest request,
        bool take,
        string? key,
        CancellationToken ct
    ) =>
        Change(actor, id, take ? "take" : "start", request, request.Version, key, (ticket, project, now) =>
        {
            var member = policy.RequireDeveloper(actor.Id, project);
            if (ticket.Status != TicketStatus.New)
                throw TrackerRules.Conflict("Начать работу можно только с новым тикетом.");
            var old = Snapshot(ticket);
            if (take)
            {
                if (ticket.AssigneeMembershipId is not null)
                    throw TrackerRules.Conflict("Тикет уже назначен.");
                ticket.Assign(member);
            }
            else if (ticket.AssigneeMembershipId != member.Id)
                throw TrackerRules.Denied("Начать назначенный тикет может только его исполнитель.");
            ticket.Start();
            var entry = events.Record(actor, project, now, take ? "Тикет взят в работу" : "Начата работа",
                ticket: ticket, before: old, after: Snapshot(ticket));
            events.Notify(entry, project, [ticket.ReporterId], $"Начата работа по тикету #{ticket.Number}.");
            return Task.FromResult("Тикет в работе.");
        }, ct);

    public Task<CommandResult> ChangePriority(
        UserAccount actor,
        Guid id,
        PriorityRequest request,
        string? key,
        CancellationToken ct
    ) =>
        Change(actor, id, "priority", request, request.Version, key, (ticket, project, now) =>
        {
            policy.RequireTesterOrLeader(actor.Id, project);
            RequireOpen(ticket);
            RequirePriority(request.Priority);
            if (request.Priority == ticket.Priority)
                throw TrackerRules.Conflict("Выберите другой приоритет.");
            var reason = TrackerRules.Text(request.Reason, "Основание изменения приоритета", 4000);
            var old = ticket.Priority;
            ticket.ChangePriority(request.Priority);
            var entry = events.Record(actor, project, now, "Изменён приоритет", reason, ticket,
                before: new { Priority = old }, after: new { ticket.Priority });
            IEnumerable<Guid> targets = [ticket.ReporterId];
            if (ticket.Assignee is not null)
                targets = targets.Append(ticket.Assignee.UserId);
            if (ticket.Priority == TicketPriority.Critical)
                targets = targets.Concat(ProjectPolicy.ActiveUsers(project));
            events.Notify(entry, project, targets, $"Приоритет тикета #{ticket.Number}: {ticket.Priority}. Основание: {reason}");
            return Task.FromResult("Приоритет сохранён.");
        }, ct);

    public Task<CommandResult> SetDeadline(
        UserAccount actor,
        Guid id,
        DeadlineRequest request,
        string? key,
        CancellationToken ct
    ) =>
        Change(actor, id, "deadline", request, request.Version, key, (ticket, project, now) =>
        {
            policy.RequireDeadlineEditor(actor.Id, project, ticket);
            RequireOpen(ticket);
            var reason = TrackerRules.Optional(request.Reason, "Основание изменения дедлайна", 4000);
            var date = ParseDeadline(request.Deadline, now);
            if (ticket.DueDate == date)
                throw TrackerRules.Conflict("Дата дедлайна уже установлена.");
            var old = new { ticket.DueDate, ticket.DeadlineSetById };
            ticket.SetDeadline(date, actor.Id);
            var entry = events.Record(actor, project, now, "Изменён дедлайн", reason, ticket,
                before: old, after: new { ticket.DueDate, ticket.DeadlineSetById });
            IEnumerable<Guid> targets = [ProjectPolicy.Leader(project)];
            if (ticket.Assignee is not null)
                targets = targets.Append(ticket.Assignee.UserId);
            events.Notify(entry, project, targets, $"Дедлайн тикета #{ticket.Number}: {date:yyyy-MM-dd}.");
            return Task.FromResult("Дедлайн сохранён.");
        }, ct);

    public Task<SubmissionResult> Submit(
        UserAccount actor,
        Guid id,
        SubmitReviewRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"ticket.submit/{id}", request, key, async now =>
        {
            var (ticket, project) = await Load(id, ct);
            TrackerRules.CheckVersion(request.Version, ticket.Version);
            var member = policy.RequireDeveloper(actor.Id, project);
            if (member.Id != ticket.AssigneeMembershipId)
                throw TrackerRules.Denied("Отправить результат может только текущий исполнитель.");
            if (ticket.Status != TicketStatus.InProgress)
                throw TrackerRules.Conflict("Отправить результат можно только для тикета в работе.");
            if (!Enum.IsDefined(request.Resolution))
                throw TrackerRules.Invalid("Неизвестный вид результата.");

            var (reason, release, link, candidate) = await ResultData(ticket, project.GitRemoteUrl, request, ct);
            var old = Snapshot(ticket);
            var attempt = ticket.Submit(actor.Id, request.Resolution, reason, release, link, candidate, now);
            db.Submissions.Add(attempt);
            var files = attachments.Attach(actor.Id, new AttachmentOwner(SubmissionId: attempt.Id), request.Files);
            var entry = events.Record(actor, project, now, "Отправлен результат на ревью", reason, ticket, attempt, old,
                new { ticket.Status, attempt.Kind, attempt.AttemptNo, attempt.SelectedDuplicateId, attempt.Release, attempt.ChangeUrl });
            events.Notify(entry, project, ProjectPolicy.Reviewers(project, actor.Id).Append(ticket.ReporterId),
                $"Результат по тикету #{ticket.Number} ожидает проверки.");
            return ProjectQueries.SubmissionDetails(attempt, files, []);
        }, ct);

    public Task<ReviewResult> Review(
        UserAccount actor,
        Guid id,
        Guid? attemptId,
        VerifyTicketRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"ticket.review/{id}/{attemptId}", request, key, async now =>
        {
            var (ticket, project) = await Load(id, ct);
            TrackerRules.CheckVersion(request.Version, ticket.Version);
            var chosen = attemptId ?? request.SubmissionId;
            if (chosen is null || (request.SubmissionId is Guid bodyId && bodyId != chosen))
                throw TrackerRules.Invalid("Укажите конкретную отправку результата.");
            var attempt = ticket.Submissions.SingleOrDefault(a => a.Id == chosen && a.State == SubmissionState.Pending);
            if (ticket.Status != TicketStatus.OnReview || attempt is null)
                throw TrackerRules.Conflict("Указанная отправка больше не ожидает решения.");
            policy.RequireReviewer(actor.Id, project, attempt);
            var remark = request.Approved
                ? TrackerRules.Optional(request.Comment, "Замечание", 4000)
                : TrackerRules.Text(request.Comment, "Замечание для доработки", 4000);
            if (request.Approved && request.Files is { Count: > 0 })
                throw TrackerRules.Invalid("Вложения решения допустимы только при возврате на доработку.");

            var decision = new ReviewDecision
            {
                SubmissionId = attempt.Id,
                ReviewerId = actor.Id,
                Accepted = request.Approved,
                Remark = remark,
                DecidedAt = now
            };
            var old = Snapshot(ticket);
            Ticket? original = null;
            if (!request.Approved)
                ticket.ReturnForChanges(attempt, decision);
            else if (attempt.Kind == ResolutionType.Duplicate)
                original = await duplicates.AcceptAndNormalize(actor, project, ticket, attempt, decision, now, ct);
            else
                ticket.Accept(attempt, decision);

            db.Decisions.Add(decision);
            var files = attachments.Attach(actor.Id, new AttachmentOwner(ReviewDecisionId: decision.Id), request.Files);
            var action = request.Approved ? "Результат принят" : "Результат возвращён на доработку";
            var entry = events.Record(actor, project, now, action, remark, ticket, attempt, old,
                new { ticket.Status, attempt.Kind, attempt.State, attempt.SelectedDuplicateId,
                    CanonicalOriginalId = original?.Id, CanonicalNumber = original?.Number, CanonicalTitle = original?.Title });
            events.Notify(entry, project, [attempt.AuthorId, ticket.ReporterId], $"Тикет #{ticket.Number}. {action}.");
            return ProjectQueries.ReviewDetails(decision, files);
        }, ct);

    public Task<TicketCommentDto> Comment(
        UserAccount actor,
        Guid id,
        AddCommentRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"ticket.comment/{id}", request, key, async now =>
        {
            var (ticket, project) = await Load(id, ct);
            policy.RequireMembership(actor.Id, project);
            var text = TrackerRules.Text(request.Text, "Текст комментария", 10000);
            var comment = ticket.AddComment(actor.Id, text, now);
            comment.Author = actor;
            var mentions = ProjectQueries.Mentions(text);
            comment.Mentions.AddRange(project.Members.Where(m => m.LeftAt is null && mentions.Contains(m.User.Username)));
            db.Comments.Add(comment);
            var files = attachments.Attach(actor.Id, new AttachmentOwner(CommentId: comment.Id), request.Files);
            var entry = events.Record(actor, project, now, "Добавлен комментарий", ticket: ticket, after: new { CommentId = comment.Id });
            events.Notify(entry, project, comment.Mentions.Select(m => m.UserId).Append(ticket.ReporterId),
                $"Новый комментарий к тикету #{ticket.Number}.");
            return ProjectQueries.CommentDetails(comment, files);
        }, ct);

    private Task<CommandResult> Change<T>(
        UserAccount actor,
        Guid id,
        string operation,
        T request,
        long? version,
        string? key,
        Func<Ticket, Project, DateTime, Task<string>> action,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"ticket.{operation}/{id}", request, key, async now =>
        {
            var (ticket, project) = await Load(id, ct);
            policy.RequireMembership(actor.Id, project);
            TrackerRules.CheckVersion(version, ticket.Version);
            var message = await action(ticket, project, now);
            return new CommandResult(message, ticket.Version);
        }, ct);

    private async Task<(Ticket Ticket, Project Project)> Load(Guid id, CancellationToken ct)
    {
        var ticket = await db.Tickets
            .Include(t => t.Assignee)
            .Include(t => t.Submissions)
            .SingleOrDefaultAsync(t => t.Id == id, ct)
            ?? throw TrackerRules.Missing("Тикет не найден.");
        commands.ScopeReplay(ticket.ProjectId);
        return (ticket, await policy.Load(ticket.ProjectId, ct));
    }

    private async Task<(string? Reason, string? Release, string? Link, Guid? Candidate)> ResultData(Ticket ticket, string remote,
        SubmitReviewRequest request, CancellationToken ct)
    {
        if (request.Resolution == ResolutionType.Fixed)
            return (null, TrackerRules.Text(request.ReleaseVersion, "Релиз исправления", 100),
                TrackerRules.ChangeUrl(request.MergeRequestUrl, remote), null);

        var reason = TrackerRules.Text(request.Justification, "Обоснование результата", 4000);
        if (request.Resolution != ResolutionType.Duplicate)
            return (reason, null, null, null);
        var candidate = request.OriginalTicketId ?? throw TrackerRules.Invalid("Выберите исходный тикет.");
        await duplicates.ValidateCandidate(ticket.ProjectId, ticket.Id, candidate, ct);
        return (reason, null, null, candidate);
    }

    private static void RequireOpen(Ticket ticket)
    {
        if (ticket.Status == TicketStatus.Closed)
            throw TrackerRules.Conflict("Параметры закрытого тикета неизменяемы.");
    }

    private static void RequirePriority(TicketPriority priority)
    {
        if (!Enum.IsDefined(priority))
            throw TrackerRules.Invalid("Неизвестный приоритет.");
    }

    private static DateOnly ParseDeadline(string value, DateTime now)
    {
        // Old clients serialize a date control to UTC midnight. Storage is always a calendar date.
        var text = value.EndsWith("T00:00:00.000Z", StringComparison.Ordinal) ? value[..^14] : value;
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw TrackerRules.Invalid("Передайте календарную дату в формате yyyy-MM-dd.");
        TrackerRules.DueDate(date, now);
        return date;
    }

    private static object Snapshot(Ticket t) => new
    {
        t.Number, t.Title, t.Status, t.Priority, t.FoundVersion, t.DueDate, t.DeadlineSetById,
        t.AssigneeMembershipId, AssigneeUserId = t.Assignee?.UserId, t.CanonicalOriginalId
    };
}
