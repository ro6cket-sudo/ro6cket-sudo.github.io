using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;

namespace StudentTracker.Services;

public sealed class TrackerFault(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

internal static partial class TrackerRules
{
    private static readonly TimeZoneInfo ProductZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tomsk");

    public static TrackerFault Invalid(string message) => new(400, message);
    public static TrackerFault Denied(string message) => new(403, message);
    public static TrackerFault Missing(string message) => new(404, message);
    public static TrackerFault Conflict(string message) => new(409, message);

    public static DateOnly Today(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, ProductZone));

    public static string Text(string? value, string label, int limit) =>
        Optional(value, label, limit) ?? throw Invalid($"Заполните поле «{label}».");

    public static string? Optional(string? value, string label, int limit)
    {
        value = value?.Trim();
        if (value?.Length > limit)
            throw Invalid($"Поле «{label}» должно содержать не более {limit} символов.");
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static string Url(string? value, string label, bool allowSsh = false)
    {
        var url = Text(value, label, 2048);
        if (allowSsh && SshRemote().IsMatch(url))
            return url;
        if (Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme == "https"
            && address.Host.Length > 0 && address.UserInfo.Length == 0 && address.Query.Length == 0
            && !url.Any(char.IsWhiteSpace))
            return url;
        throw Invalid($"Неверная ссылка «{label}».");
    }

    public static string ChangeUrl(string? value, string remote)
    {
        var url = Url(value, "Ссылка на MR или коммит");
        var change = new Uri(url);
        var repository = new Uri(SshRemote().IsMatch(remote)
            ? "https://" + remote[4..].Replace(':', '/')
            : remote);
        var path = repository.AbsolutePath.TrimEnd('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            path = path[..^4];

        if (change.Authority != repository.Authority ||
            !change.AbsolutePath.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase) ||
            !ChangePath().IsMatch(change.AbsolutePath[(path.Length + 1)..]))
            throw Invalid("Укажите ссылку на MR, pull request или коммит в репозитории проекта.");
        return url;
    }

    [GeneratedRegex(@"^(?:-/)?(?:commits?/[0-9a-fA-F]{7,64}|(?:merge_requests|pull|pulls|pull-requests|pullrequest)/[1-9][0-9]*)/?$")]
    private static partial Regex ChangePath();

    public static string Email(string? value)
    {
        var email = Text(value, "Email", 320);
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
            throw Invalid("Неверный email.");
        return email.ToLowerInvariant();
    }

    public static List<ProjectRole> Roles(IEnumerable<ProjectRole>? roles)
    {
        var normalized = roles?.Distinct().Order().ToList() ?? [];
        if (normalized.Count is < 1 or > 2 || normalized.Any(r => r is not (ProjectRole.Developer or ProjectRole.Tester)))
            throw Invalid("Выберите одну или обе функциональные роли: разработчик и тестировщик.");
        return normalized;
    }

    public static void CheckVersion(long? expected, long current)
    {
        if (expected is not null && expected != current)
            throw Conflict("Данные изменились. Обновите их и повторите действие.");
    }

    public static void DueDate(DateOnly date, DateTime now)
    {
        if (date < Today(now))
            throw Invalid("Дедлайн не может быть раньше сегодняшней даты по Томску.");
    }

    [GeneratedRegex(@"^git@[A-Za-z0-9][A-Za-z0-9.-]*:[^\s?#]+$")]
    private static partial Regex SshRemote();
}

public sealed class ProjectPolicy(TrackerDb db)
{
    public async Task<Project> Load(Guid id, CancellationToken ct) =>
        await db.Projects.Include(p => p.Members).ThenInclude(m => m.User).SingleOrDefaultAsync(p => p.Id == id, ct)
        ?? throw TrackerRules.Missing("Проект не найден.");

    public ProjectMembership RequireMembership(Guid actor, Project project) =>
        project.Members.SingleOrDefault(m => m.UserId == actor && m.LeftAt is null)
        ?? throw TrackerRules.Denied("Необходимо действующее участие в проекте.");

    public bool IsLeader(Guid actor, Project project) =>
        RequireMembership(actor, project).Id == project.LeaderMembershipId;

    public void RequireLeader(Guid actor, Project project)
    {
        if (!IsLeader(actor, project))
            throw TrackerRules.Denied("Действие доступно руководителю проекта.");
    }

    public ProjectMembership RequireDeveloper(Guid actor, Project project) =>
        RequireRole(actor, project, ProjectRole.Developer);

    public ProjectMembership RequireTester(Guid actor, Project project) =>
        RequireRole(actor, project, ProjectRole.Tester);

    public void RequireTesterOrLeader(Guid actor, Project project)
    {
        var member = RequireMembership(actor, project);
        if (member.Id != project.LeaderMembershipId && !member.Has(ProjectRole.Tester))
            throw TrackerRules.Denied("Действие доступно тестировщику или руководителю проекта.");
    }

    public void RequireReviewer(Guid actor, Project project, Submission attempt)
    {
        RequireTester(actor, project);
        if (actor == attempt.AuthorId)
            throw TrackerRules.Denied("Автор отправки не может проверить собственный результат.");
    }

    public void RequireDeadlineEditor(Guid actor, Project project, Ticket ticket)
    {
        var member = RequireMembership(actor, project);
        if (member.Id == project.LeaderMembershipId || member.Has(ProjectRole.Developer)
            && member.Id == ticket.AssigneeMembershipId && (ticket.DeadlineSetById is null || actor == ticket.DeadlineSetById))
            return;
        throw TrackerRules.Denied("Изменить срок может руководитель либо исполнитель, если он установил срок или срока ещё нет.");
    }

    public ProjectMembership ActiveTarget(Project project, Guid user) =>
        project.Members.SingleOrDefault(m => m.UserId == user && m.LeftAt is null)
        ?? throw TrackerRules.Missing("Действующий участник не найден.");

    public static IEnumerable<Guid> Reviewers(Project project, Guid author) =>
        project.Members.Where(m => m.Has(ProjectRole.Tester) && m.UserId != author).Select(m => m.UserId);

    public static IEnumerable<Guid> ActiveUsers(Project project) =>
        project.Members.Where(m => m.LeftAt is null).Select(m => m.UserId);

    public static Guid Leader(Project project) =>
        project.Members.Single(m => m.Id == project.LeaderMembershipId).UserId;

    private ProjectMembership RequireRole(Guid actor, Project project, ProjectRole role)
    {
        var member = RequireMembership(actor, project);
        return member.Has(role) ? member : throw TrackerRules.Denied("У вас нет требуемой роли в проекте.");
    }
}
