using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudentTracker.Data;
using StudentTracker.Models;
using StudentTracker.Models.DTOs;
using StudentTracker.Services;

namespace StudentTracker.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class TrackerController(
    TrackerDb db,
    ProjectService projects,
    TicketService tickets,
    ProjectQueries queries,
    NotificationService notifications,
    CommandExecutor commands
) : ControllerBase
{
    private Guid ActorId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string? Key => Request.Headers.TryGetValue("Idempotency-Key", out var value) ? value.ToString() : null;

    [HttpGet("users/me")]
    public async Task<UserProfileDto> Me(CancellationToken ct)
    {
        var actor = await Actor(ct);
        return new UserProfileDto(actor.Id, actor.Username, actor.FullName, actor.Email);
    }

    [HttpGet("projects")]
    public Task<IReadOnlyList<ProjectListItemDto>> Projects(CancellationToken ct) =>
        queries.ProjectsOf(ActorId, ct);

    [HttpGet("projects/{id:guid}")]
    public Task<ProjectDetailsDto> Project(Guid id, CancellationToken ct) =>
        queries.Project(ActorId, id, ct);

    [HttpPost("projects")]
    public async Task<IActionResult> CreateProject(CreateProjectRequest request, CancellationToken ct)
    {
        var project = await projects.Create(await Actor(ct), request, Key, ct);
        return CreatedAtAction(nameof(Project), new { id = project.Id }, project);
    }

    [HttpPut("projects/{id:guid}")]
    public async Task<ProjectDetailsDto> EditProject(
        Guid id,
        UpdateProjectRequest request,
        CancellationToken ct
    ) =>
        await projects.Edit(await Actor(ct), id, request, Key, ct);

    [HttpDelete("projects/{id:guid}")]
    public async Task<CommandResult> DeleteProject(
        Guid id,
        DeleteProjectRequest request,
        CancellationToken ct
    ) =>
        await projects.Delete(await Actor(ct), id, request, Key, ct);

    [HttpGet("projects/{id:guid}/members")]
    public Task<IReadOnlyList<ProjectMemberDto>> Members(Guid id, CancellationToken ct) =>
        queries.Members(ActorId, id, ct);

    [HttpGet("projects/{id:guid}/invites")]
    public Task<IReadOnlyList<ProjectInviteDto>> ProjectInvites(Guid id, CancellationToken ct) =>
        queries.Invitations(ActorId, id, ct);

    [HttpPost("projects/{id:guid}/invites")]
    public async Task<ProjectInviteDto> Invite(
        Guid id,
        InviteMemberRequest request,
        CancellationToken ct
    ) =>
        await projects.Invite(await Actor(ct), id, request, Key, ct);

    [HttpGet("invites/my")]
    public Task<IReadOnlyList<ProjectInviteDto>> MyInvites(CancellationToken ct) =>
        queries.Invitations(ActorId, null, ct);

    [HttpPost("invites/{id:guid}/accept")]
    public async Task<CommandResult> AcceptInvite(Guid id, CancellationToken ct) =>
        await projects.Respond(await Actor(ct), id, true, Key, ct);

    [HttpPost("invites/{id:guid}/decline")]
    public async Task<CommandResult> DeclineInvite(Guid id, CancellationToken ct) =>
        await projects.Respond(await Actor(ct), id, false, Key, ct);

    [HttpPost("invites/{id:guid}/revoke")]
    public async Task<CommandResult> RevokeInvite(Guid id, CancellationToken ct) =>
        await projects.Revoke(await Actor(ct), id, Key, ct);

    [HttpPost("projects/{id:guid}/members/{user:guid}/impact")]
    public Task<CompositionImpact> Impact(
        Guid id,
        Guid user,
        CompositionRequest request,
        CancellationToken ct
    ) =>
        projects.AnalyzeCompositionChange(ActorId, id, user, request, ct);

    [HttpPut("projects/{id:guid}/members/{user:guid}/roles")]
    public async Task<CommandResult> Roles(
        Guid id,
        Guid user,
        CompositionRequest request,
        CancellationToken ct
    ) =>
        await projects.ChangeComposition(await Actor(ct), id, user, request with { Exclude = false }, Key, ct);

    [HttpDelete("projects/{id:guid}/members/{user:guid}")]
    public async Task<CommandResult> Exclude(
        Guid id,
        Guid user,
        CompositionRequest request,
        CancellationToken ct
    ) =>
        await projects.ChangeComposition(await Actor(ct), id, user, request with { Exclude = true }, Key, ct);

    [HttpPost("projects/{id:guid}/leadership")]
    public async Task<CommandResult> Transfer(Guid id, TransferRequest request, CancellationToken ct) =>
        await projects.Transfer(await Actor(ct), id, request, Key, ct);

    [HttpGet("projects/{id:guid}/tickets")]
    public async Task<IReadOnlyList<TicketListItemDto>> ListTickets(
        Guid id,
        [FromQuery] TicketFilters filters,
        CancellationToken ct
    ) =>
        (await queries.Tickets(ActorId, id, filters, filters.Page is not null, ct)).Items;

    [HttpGet("projects/{id:guid}/tickets/page")]
    public Task<TicketPageDto> TicketPage(
        Guid id,
        [FromQuery] TicketFilters filters,
        CancellationToken ct
    ) =>
        queries.Tickets(ActorId, id, filters, true, ct);

    [HttpPost("projects/{id:guid}/tickets")]
    public async Task<IActionResult> CreateTicket(
        Guid id,
        CreateIssueRequest request,
        CancellationToken ct
    )
    {
        var ticket = await tickets.Create(await Actor(ct), id, request, Key, ct);
        return CreatedAtAction(nameof(Card), new { id = ticket.Id }, ticket);
    }

    [HttpGet("tickets/{id:guid}")]
    public Task<TicketDetailsDto> Card(Guid id, CancellationToken ct) => queries.Card(ActorId, id, ct);

    [HttpGet("tickets/{id:guid}/history")]
    public Task<List<TicketHistoryItemDto>> History(Guid id, CancellationToken ct) =>
        queries.History(ActorId, id, ct);

    [HttpPatch("tickets/{id:guid}/assign")]
    public async Task<CommandResult> Assign(Guid id, AssignTicketRequest request, CancellationToken ct) =>
        await tickets.Assign(await Actor(ct), id, request, Key, ct);

    [HttpPost("tickets/{id:guid}/take")]
    public async Task<CommandResult> Take(Guid id, StartTicketRequest request, CancellationToken ct) =>
        await tickets.Start(await Actor(ct), id, request, true, Key, ct);

    [HttpPost("tickets/{id:guid}/start")]
    public async Task<CommandResult> Start(Guid id, StartTicketRequest request, CancellationToken ct) =>
        await tickets.Start(await Actor(ct), id, request, false, Key, ct);

    [HttpPatch("tickets/{id:guid}/priority")]
    public async Task<CommandResult> Priority(Guid id, PriorityRequest request, CancellationToken ct) =>
        await tickets.ChangePriority(await Actor(ct), id, request, Key, ct);

    [HttpPatch("tickets/{id:guid}/deadline")]
    public async Task<CommandResult> Deadline(Guid id, DeadlineRequest request, CancellationToken ct) =>
        await tickets.SetDeadline(await Actor(ct), id, request, Key, ct);

    [HttpPost("tickets/{id:guid}/submissions")]
    [HttpPost("tickets/{id:guid}/review")]
    public async Task<SubmissionResult> Submit(
        Guid id,
        SubmitReviewRequest request,
        CancellationToken ct
    ) =>
        await tickets.Submit(await Actor(ct), id, request, Key, ct);

    [HttpPost("tickets/{id:guid}/submissions/{attempt:guid}/decision")]
    public async Task<ReviewResult> Review(
        Guid id,
        Guid attempt,
        VerifyTicketRequest request,
        CancellationToken ct
    ) =>
        await tickets.Review(await Actor(ct), id, attempt, request, Key, ct);

    [HttpPost("tickets/{id:guid}/verify")]
    public async Task<ReviewResult> ReviewLegacy(
        Guid id,
        VerifyTicketRequest request,
        CancellationToken ct
    ) =>
        await tickets.Review(await Actor(ct), id, null, request, Key, ct);

    [HttpPost("tickets/{id:guid}/comments")]
    public async Task<TicketCommentDto> Comment(Guid id, AddCommentRequest request, CancellationToken ct) =>
        await tickets.Comment(await Actor(ct), id, request, Key, ct);

    [HttpGet("attachments/{id:guid}")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var file = await queries.Attachment(ActorId, id, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(file.Content, file.MediaType, file.FileName);
    }

    [HttpGet("notifications")]
    public Task<List<Notification>> Notifications(CancellationToken ct) =>
        notifications.List(ActorId, ct);

    [HttpPatch("notifications/{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        await commands.Run(ActorId, $"notification.read/{id}", null, Key, async now =>
        {
            await notifications.MarkRead(ActorId, id, now, ct);
            return true;
        }, ct);
        return NoContent();
    }

    private async Task<UserAccount> Actor(CancellationToken ct) =>
        await db.Accounts.SingleOrDefaultAsync(a => a.Id == ActorId, ct)
        ?? throw new TrackerFault(StatusCodes.Status401Unauthorized, "Учётная запись не найдена.");
}
