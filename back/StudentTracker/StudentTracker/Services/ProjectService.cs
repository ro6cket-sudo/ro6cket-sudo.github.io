using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Services;

public sealed class ProjectService(
    TrackerDb db, ProjectPolicy policy, NotificationService events, CommandExecutor commands)
{
    public Task<ProjectDetailsDto> Create(UserAccount actor, CreateProjectRequest request, string? key, CancellationToken ct) =>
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

    public Task<ProjectDetailsDto> Edit(UserAccount actor, Guid projectId, UpdateProjectRequest request, string? key, CancellationToken ct) =>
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

    public Task<ProjectInviteDto> Invite(UserAccount actor, Guid projectId, InviteMemberRequest request, string? key, CancellationToken ct) =>
        commands.Run(actor.Id, $"project.invite/{projectId}", request, key, async now =>
        {
            var project = await policy.Load(projectId, ct);
            policy.RequireLeader(actor.Id, project);
            var identity = TrackerRules.Text(request.Recipient ?? request.Email, "Email или никнейм", 320)
                .TrimStart('@').ToLowerInvariant();
            commands.ScopeReplay(project.Id);
            var recipient = await db.Accounts.SingleOrDefaultAsync(u => u.Email == identity || u.Username == identity, ct)
                ?? throw TrackerRules.Missing("Пользователь не найден.");
            var roles = TrackerRules.Roles(request.Roles);
            if (project.Members.Any(m => m.UserId == recipient.Id && m.LeftAt is null))
                throw TrackerRules.Conflict("Пользователь уже состоит в проекте.");
            var pending = db.Invitations.Where(i => i.ProjectId == projectId && i.RecipientId == recipient.Id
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

    public Task<CommandResult> Respond(UserAccount actor, Guid invitationId, bool accept, string? key, CancellationToken ct) =>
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

    public Task<CommandResult> Revoke(UserAccount actor, Guid invitationId, string? key, CancellationToken ct) =>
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

    public Task<int> ExpireInvitations(CancellationToken ct) =>
        commands.Run(Guid.Empty, "invite.expiry", null, null, async now =>
        {
            var expired = await db.Invitations.Where(i => i.Status == InvitationStatus.Pending && i.ExpiresAt <= now).ToListAsync(ct);
            foreach (var invitation in expired)
                Expire(invitation, now);
            return expired.Count;
        }, ct);

    private async Task ChangeDetails(Project project, string name, string? description, string version, string remote, CancellationToken ct)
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

    private static object Details(Project p) => new { p.Name, p.Description, p.SoftwareVersion, p.GitRemoteUrl };
}
