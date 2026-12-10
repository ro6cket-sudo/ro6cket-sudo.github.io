using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Services;

public sealed class ProjectService(
    TrackerDb db,
    ProjectPolicy policy,
    NotificationService events,
    ICredentialVerifier credentials,
    CommandExecutor commands
)
{
    public Task<ProjectDetailsDto> Create(
        UserAccount actor,
        CreateProjectRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, "project.create", request, key, async now =>
        {
            var roles = TrackerRules.Roles(request.CreatorRoles);
            var project = new Project { CreatedAt = now };
            await ChangeDetails(project, request.Name, request.Description, request.SoftwareVersion, request.GitRemoteUrl, ct);
            var leader = project.AddMember(actor.Id, roles, now);
            leader.User = actor;
            project.TransferLeadership(leader);
            db.Projects.Add(project);
            events.Record(actor, project, now, "Создан проект", after: Details(project));
            return ProjectQueries.ProjectDetails(project, 0);
        }, ct);

    public Task<ProjectDetailsDto> Edit(
        UserAccount actor,
        Guid projectId,
        UpdateProjectRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"project.edit/{projectId}", request, key, async now =>
        {
            var project = await policy.Load(projectId, ct);
            policy.RequireLeader(actor.Id, project);
            TrackerRules.CheckVersion(request.Version, project.Version);
            var before = Details(project);
            await ChangeDetails(project, request.Name, request.Description, request.SoftwareVersion, request.GitRemoteUrl, ct);
            var entry = events.Record(actor, project, now, "Изменены данные проекта", before: before, after: Details(project));
            events.Notify(entry, project, ProjectPolicy.ActiveUsers(project), $"Изменены данные проекта «{project.Name}».");
            var ticketCount = await db.Tickets.CountAsync(t => t.ProjectId == projectId, ct);
            return ProjectQueries.ProjectDetails(project, ticketCount);
        }, ct);

    public Task<ProjectInviteDto> Invite(
        UserAccount actor,
        Guid projectId,
        InviteMemberRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"project.invite/{projectId}", request, key, async now =>
        {
            var project = await policy.Load(projectId, ct);
            policy.RequireLeader(actor.Id, project);
            var identity = TrackerRules.Text(request.Recipient ?? request.Email, "Email или никнейм", 320)
                .TrimStart('@').ToLowerInvariant();
            commands.ScopeReplay(project.Id);
            var recipient = await db.Accounts
                .SingleOrDefaultAsync(u => u.Email == identity || u.Username == identity, ct)
                ?? throw TrackerRules.Missing("Пользователь не найден.");
            var roles = TrackerRules.Roles(request.Roles);
            if (project.Members.Any(m => m.UserId == recipient.Id && m.LeftAt is null))
                throw TrackerRules.Conflict("Пользователь уже состоит в проекте.");
            var pending = db.Invitations
                .Where(i => i.ProjectId == projectId && i.RecipientId == recipient.Id
                && i.Status == InvitationStatus.Pending);
            var active = await pending.SingleOrDefaultAsync(ct);
            if (active?.IsActive(now) == true)
                throw TrackerRules.Conflict("Для этого пользователя уже есть действующее приглашение.");
            if (active is not null)
            {
                Expire(active, now);
                await db.SaveChangesAsync(ct);
            }

            var invite = project.Invite(actor.Id, recipient.Id, roles, now);
            invite.Project = project;
            invite.Sender = actor;
            invite.Recipient = recipient;
            db.Invitations.Add(invite);
            var entry = events.Record(actor, project, now, "Отправлено приглашение",
                after: new { invite.Id, invite.Roles, invite.ExpiresAt, RecipientId = recipient.Id });
            events.Notify(entry, project, [recipient.Id], $"{actor.FullName} приглашает вас в проект «{project.Name}».",
                invite, recipient.Email);
            return ProjectQueries.InviteDetails(invite, now);
        }, ct);

    public Task<CommandResult> Respond(
        UserAccount actor,
        Guid invitationId,
        bool accept,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"invite.respond/{invitationId}", accept, key, async now =>
        {
            var invite = await FindInvitation(invitationId, ct);
            if (invite.RecipientId != actor.Id)
                throw TrackerRules.Denied("Ответить может только адресат приглашения.");
            commands.ScopeReplay(invite.ProjectId, requireMembership: false);
            RequireActive(invite, now);
            var project = await policy.Load(invite.ProjectId, ct);

            if (accept)
            {
                if (project.Members.Any(m => m.UserId == actor.Id && m.LeftAt is null))
                    throw TrackerRules.Conflict("Вы уже состоите в проекте.");
                invite.Accept();
                var member = project.AddMember(actor.Id, invite.Roles.ToList(), now);
                db.Memberships.Add(member);
            }
            else
                invite.Decline();

            var message = accept ? "Приглашение принято." : "Приглашение отклонено.";
            var entry = events.Record(actor, project, now, message,
                before: new { invite.Id, Status = InvitationStatus.Pending },
                after: new { invite.Id, invite.Status, invite.Roles, invite.ExpiresAt });
            events.Notify(entry, project, [ProjectPolicy.Leader(project)], $"{actor.FullName}: {message}", invite);
            return new CommandResult(message);
        }, ct);

    public Task<CommandResult> Revoke(
        UserAccount actor,
        Guid invitationId,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"invite.revoke/{invitationId}", null, key, async now =>
        {
            var invite = await FindInvitation(invitationId, ct);
            var project = await policy.Load(invite.ProjectId, ct);
            policy.RequireLeader(actor.Id, project);
            commands.ScopeReplay(project.Id);
            RequireActive(invite, now);
            invite.Revoke();
            var entry = events.Record(actor, project, now, "Приглашение отозвано",
                before: new { invite.Id, Status = InvitationStatus.Pending },
                after: new { invite.Id, invite.Status, invite.Roles, invite.ExpiresAt });
            events.Notify(entry, project, [invite.RecipientId], $"Приглашение в проект «{project.Name}» отозвано.", invite);
            return new CommandResult("Приглашение отозвано.");
        }, ct);

    public async Task<CompositionImpact> AnalyzeCompositionChange(
        Guid actor,
        Guid projectId,
        Guid userId,
        CompositionRequest request,
        CancellationToken ct
    )
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var project = await policy.Load(projectId, ct);
        var (_, impact, _) = await Analyze(actor, project, userId, request, ct);
        return impact;
    }

    public Task<int> ExpireInvitations(CancellationToken ct) =>
        commands.Run(Guid.Empty, "invite.expiry", null, null, async now =>
        {
            var expired = await db.Invitations
                .Where(i => i.Status == InvitationStatus.Pending && i.ExpiresAt <= now)
                .ToListAsync(ct);
            foreach (var invitation in expired)
                Expire(invitation, now);
            return expired.Count;
        }, ct);

    public Task<CommandResult> ChangeRoles(
        UserAccount actor,
        Guid projectId,
        Guid userId,
        ChangeRolesRequest request,
        string? key,
        CancellationToken ct
    ) =>
        ChangeComposition(actor, projectId, userId,
            new CompositionRequest(request.Roles, false, request.Confirmation), key, ct);

    public Task<CommandResult> Exclude(
        UserAccount actor,
        Guid projectId,
        Guid userId,
        ExcludeMemberRequest request,
        string? key,
        CancellationToken ct
    ) =>
        ChangeComposition(actor, projectId, userId,
            new CompositionRequest(request.Roles, true, request.Confirmation), key, ct);

    private Task<CommandResult> ChangeComposition(
        UserAccount actor,
        Guid projectId,
        Guid userId,
        CompositionRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"project.composition/{projectId}/{userId}", request, key, async now =>
        {
            var project = await policy.Load(projectId, ct);
            var (member, impact, released) = await Analyze(actor.Id, project, userId, request, ct);
            commands.ScopeReplay(project.Id);
            if (request.Confirmation != impact.Confirmation)
                throw TrackerRules.Conflict("Требуется подтверждение актуальных последствий. Повторите анализ.");

            var previousRoles = member.Roles.ToList();
            var wasTester = member.Has(ProjectRole.Tester);
            if (request.Exclude)
                member.Deactivate(now);
            else
                member.ChangeRoles(impact.Roles);
            project.CompositionChanged();

            foreach (var ticket in released)
            {
                var old = new { ticket.Status, ticket.AssigneeMembershipId };
                var pending = ticket.Submissions.SingleOrDefault(s => s.State == SubmissionState.Pending);
                ticket.ResetAfterRoleLoss(now);
                events.Record(actor, project, now, "Снято назначение после изменения состава", "Утрата роли или участия",
                    ticket, pending, old, new { ticket.Status, ticket.AssigneeMembershipId, SubmissionState = pending?.State });
            }

            var text = request.Exclude ? "Участник исключён из проекта." : "Функциональные роли изменены.";
            var entry = events.Record(actor, project, now, text, before: new { member.UserId, Roles = previousRoles },
                after: new { member.UserId, member.Roles, member.LeftAt, WasTester = wasTester,
                    Released = impact.ReleasedAssignments.Select(t => t.Id),
                    Cancelled = impact.CancelledSubmissions.Select(t => t.SubmissionId),
                    ReviewsWithoutTester = impact.ReviewsWithoutTester.Select(t => t.Id) });
            events.Notify(entry, project, [member.UserId], $"{text} Проект «{project.Name}».");
            if (member.UserId != ProjectPolicy.Leader(project) && released.Count > 0)
                events.Notify(entry, project, [ProjectPolicy.Leader(project)],
                    $"Освобождено назначений: {released.Count}. Отменено ожидающих результатов: {impact.CancelledSubmissions.Count}.");
            return new CommandResult(text, project.Version);
        }, ct);

    public Task<CommandResult> Transfer(
        UserAccount actor,
        Guid projectId,
        TransferRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"project.transfer/{projectId}",
            new { request.UserId, request.Version }, key, async now =>
        {
            var project = await policy.Load(projectId, ct);
            policy.RequireLeader(actor.Id, project);
            TrackerRules.CheckVersion(request.Version, project.Version);
            var next = policy.ActiveTarget(project, request.UserId);
            commands.ScopeReplay(project.Id);
            if (next.Id == project.LeaderMembershipId)
                throw TrackerRules.Invalid("Выберите другого действующего участника.");
            if (string.IsNullOrEmpty(request.Password) || request.Password.Length > 4096 || !credentials.Verify(actor, request.Password))
                throw TrackerRules.Denied("Неверный текущий пароль.");
            var previous = project.LeaderMembershipId;
            project.TransferLeadership(next);
            var entry = events.Record(actor, project, now, "Передано руководство",
                before: new { LeaderMembershipId = previous, UserId = actor.Id },
                after: new { project.LeaderMembershipId, next.UserId });
            events.Notify(entry, project, [actor.Id, next.UserId], $"Руководство проектом «{project.Name}» передано.");
            return new CommandResult("Руководство передано.", project.Version);
        }, ct);

    public Task<CommandResult> Delete(
        UserAccount actor,
        Guid projectId,
        DeleteProjectRequest request,
        string? key,
        CancellationToken ct
    ) =>
        commands.Run(actor.Id, $"project.delete/{projectId}", request, key, async now =>
        {
            var project = await policy.Load(projectId, ct);
            policy.RequireLeader(actor.Id, project);
            TrackerRules.CheckVersion(request.Version, project.Version);
            if (request.ExactName != project.Name)
                throw TrackerRules.Invalid("Для удаления введите точное название проекта.");
            var entry = events.Record(actor, project, now, "Удалён проект", before: Details(project));
            events.Notify(entry, project, ProjectPolicy.ActiveUsers(project), $"Проект «{project.Name}» удалён.");
            await db.SaveChangesAsync(ct);
            await db.CommandReceipts.Where(r => r.ProjectId == projectId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Result, "null"), ct);
            // The project owns its history and all attachment owners. Database cascades remove their bytes atomically.
            await db.Projects.Where(p => p.Id == projectId).ExecuteDeleteAsync(ct);
            return new CommandResult("Проект удалён.");
        }, ct);

    private async Task<(ProjectMembership Member, CompositionImpact Impact, List<Ticket> Released)> Analyze(Guid actor,
        Project project, Guid target, CompositionRequest request, CancellationToken ct)
    {
        policy.RequireLeader(actor, project);
        var member = policy.ActiveTarget(project, target);
        if (request.Exclude && member.Id == project.LeaderMembershipId)
            throw TrackerRules.Invalid("Перед исключением руководителя передайте руководство.");
        if (request.Exclude && request.Roles?.Count > 0)
            throw TrackerRules.Invalid("Для исключения не передавайте новый набор ролей.");
        var roles = request.Exclude ? [] : TrackerRules.Roles(request.Roles);
        if (!request.Exclude && member.Roles.Order().SequenceEqual(roles))
            throw TrackerRules.Invalid("Роли без изменений.");
        var release = member.Has(ProjectRole.Developer) && !roles.Contains(ProjectRole.Developer);
        var loseTester = member.Has(ProjectRole.Tester) && !roles.Contains(ProjectRole.Tester);
        var tickets = release || loseTester
            ? await db.Tickets.Include(t => t.Submissions).Where(t => t.ProjectId == project.Id && t.Status != TicketStatus.Closed)
                .OrderBy(t => t.Number).ToListAsync(ct)
            : [];
        var released = release ? tickets.Where(t => t.AssigneeMembershipId == member.Id).ToList() : [];
        var releasedIds = released.Select(t => t.Id).ToHashSet();
        var affected = released.Select(ImpactOf).ToList();
        var cancelled = affected.Where(t => t.SubmissionId is not null).ToList();
        var warnings = new List<TicketImpact>();
        if (loseTester)
        {
            foreach (var ticket in tickets.Where(t => t.Status == TicketStatus.OnReview && !releasedIds.Contains(t.Id)))
            {
                var pending = ticket.Submissions.Single(s => s.State == SubmissionState.Pending);
                var reviewers = ProjectPolicy.Reviewers(project, pending.AuthorId).ToList();
                if (reviewers.Count == 1 && reviewers[0] == member.UserId)
                    warnings.Add(ImpactOf(ticket));
            }
        }

        var confirmation = CommandExecutor.Fingerprint(new
        {
            actor, ProjectId = project.Id, project.Version, MembershipId = member.Id, member.UserId, request.Exclude, roles,
            affected, cancelled, warnings, ReleasedVersions = released.Select(t => t.Version)
        });
        return (member, new CompositionImpact(member.UserId, request.Exclude, roles, affected, cancelled, warnings, confirmation), released);
    }

    private async Task ChangeDetails(
        Project project,
        string name,
        string? description,
        string version,
        string remote,
        CancellationToken ct
    )
    {
        commands.ScopeReplay(project.Id);
        var normalized = TrackerRules.Text(name, "Название", 120);
        var nameKey = normalized.ToUpperInvariant();
        if (await db.Projects.AnyAsync(p => p.Id != project.Id && p.NameKey == nameKey, ct))
            throw TrackerRules.Conflict("Проект с таким названием уже существует.");
        project.ChangeDetails(normalized, TrackerRules.Optional(description, "Описание", 4000),
            TrackerRules.Text(version, "Текущая версия", 100), TrackerRules.Url(remote, "Git Remote", allowSsh: true));
    }

    private async Task<Invitation> FindInvitation(Guid id, CancellationToken ct) =>
        await db.Invitations.SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw TrackerRules.Missing("Приглашение не найдено.");

    private static void RequireActive(Invitation invite, DateTime now)
    {
        if (!invite.IsActive(now))
            throw TrackerRules.Conflict("Приглашение истекло или уже обработано.");
    }

    private void Expire(Invitation invitation, DateTime now)
    {
        invitation.MarkExpired();
        events.RecordInviteExpiry(invitation, now);
    }

    private static TicketImpact ImpactOf(Ticket ticket) => new(ticket.Id, ticket.Number, ticket.Title,
        ticket.Submissions.SingleOrDefault(s => s.State == SubmissionState.Pending)?.Id);

    private static object Details(Project p) =>
        new { p.Name, p.Description, p.SoftwareVersion, p.GitRemoteUrl };
}
