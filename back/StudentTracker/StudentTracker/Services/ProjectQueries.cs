using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Services;

public sealed class ProjectQueries(TrackerDb db, ProjectPolicy policy, TimeProvider time)
{
    public async Task<IReadOnlyList<ProjectListItemDto>> ProjectsOf(Guid actor, CancellationToken ct)
    {
        var data = await db.Memberships.AsNoTracking().Where(m => m.UserId == actor && m.LeftAt == null)
            .Join(db.Projects, m => m.ProjectId, p => p.Id, (m, p) => new
            {
                p.Id, p.Name, p.Description, p.SoftwareVersion, p.GitRemoteUrl, m.Roles,
                Leader = m.Id == p.LeaderMembershipId,
                Open = db.Tickets.Count(t => t.ProjectId == p.Id && t.Status != TicketStatus.Closed)
            }).OrderBy(p => p.Name).ToListAsync(ct);
        return data.Select(p => new ProjectListItemDto(p.Id, p.Name, p.Description, p.SoftwareVersion, p.GitRemoteUrl,
            DisplayRoles(p.Roles, p.Leader), p.Open)).ToList();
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
            .ThenBy(m => m.User.FullName).Select(m => new ProjectMemberDto(m.UserId, m.User.Username, m.User.FullName,
                m.User.Email, DisplayRoles(m.Roles, m.Id == project.LeaderMembershipId), counts.GetValueOrDefault(m.Id), m.JoinedAt)).ToList();
    }

    public async Task<IReadOnlyList<ProjectInviteDto>> Invitations(Guid actor, Guid? projectId, CancellationToken ct)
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

    public static ProjectDetailsDto ProjectDetails(Project p, int tickets)
    {
        var lead = p.Members.Single(m => m.Id == p.LeaderMembershipId).User;
        return new ProjectDetailsDto(p.Id, p.Name, p.Description, p.SoftwareVersion, p.GitRemoteUrl,
            lead.Id, lead.FullName, p.CreatedAt, tickets, p.Members.Count(m => m.LeftAt is null), p.Version);
    }

    public static ProjectInviteDto InviteDetails(Invitation i, DateTime now) =>
        new(i.Id, i.ProjectId, i.Project.Name, i.Sender.FullName, i.Recipient.Email, i.Roles, i.ExpiresAt,
            i.Status == InvitationStatus.Pending && !i.IsActive(now) ? nameof(InvitationStatus.Expired) : i.Status.ToString(),
            i.SentAt, i.Recipient.Username);

    private static List<ProjectRole> DisplayRoles(List<ProjectRole> roles, bool isLeader) =>
        isLeader ? [ProjectRole.Leader, ..roles] : roles.ToList();
}
