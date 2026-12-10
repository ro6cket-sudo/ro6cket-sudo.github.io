namespace StudentTracker.Models;

public enum InvitationStatus
{
    Pending,
    Accepted,
    Declined,
    Revoked,
    Expired
}

public enum SubmissionState
{
    Pending,
    Accepted,
    Returned,
    Cancelled
}

public enum DeliveryState
{
    Pending,
    Delivered,
    Failed
}


public sealed class UserAccount
{
    public Guid Id { get; set; }
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? PasswordHash { get; set; }
}

public sealed class UserSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? LastRefreshedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public sealed class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; private set; } = "";
    public string NameKey { get; private set; } = "";
    public string? Description { get; private set; }
    public string SoftwareVersion { get; private set; } = "";
    public string GitRemoteUrl { get; private set; } = "";
    public Guid LeaderMembershipId { get; private set; }
    public DateTime CreatedAt { get; set; }
    public int NextTicketNumber { get; private set; } = 1;
    public long Version { get; private set; } = 0;
    public List<ProjectMembership> Members { get; } = [];

    public void ChangeDetails(string name, string? description, string version, string remote)
    {
        Name = name;
        NameKey = name.ToUpperInvariant();
        Description = description;
        SoftwareVersion = version;
        GitRemoteUrl = remote;
        Version++;
    }

    public ProjectMembership AddMember(Guid accountId, List<ProjectRole> roles, DateTime now)
    {
        var member = new ProjectMembership
        {
            ProjectId = Id,
            UserId = accountId,
            JoinedAt = now
        };

        member.ChangeRoles(roles);
        Members.Add(member);
        Version++;
        return member;
    }

    public void TransferLeadership(ProjectMembership member)
    {
        LeaderMembershipId = member.Id;
        Version++;
    }

    public Invitation Invite(Guid sender, Guid recipient, List<ProjectRole> roles, DateTime now) =>
        new()
        {
            ProjectId = Id,
            SenderId = sender,
            RecipientId = recipient,
            Roles = roles,
            SentAt = now,
            ExpiresAt = now.AddHours(168)
        };

    public int AllocateTicketNumber() => NextTicketNumber++;
    public void CompositionChanged() => Version++;
}

public sealed class ProjectMembership
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public List<ProjectRole> Roles { get; private set; } = [];
    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; private set; }

    public bool Has(ProjectRole role) => LeftAt is null && Roles.Contains(role);
    public void ChangeRoles(List<ProjectRole> roles) => Roles = roles;
    public void Deactivate(DateTime at) => LeftAt = at;
}

public sealed class Invitation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public Guid SenderId { get; set; }
    public UserAccount Sender { get; set; } = null!;
    public Guid RecipientId { get; set; }
    public UserAccount Recipient { get; set; } = null!;
    public List<ProjectRole> Roles { get; set; } = [];
    public DateTime SentAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public InvitationStatus Status { get; private set; }

    public bool IsActive(DateTime now) => Status == InvitationStatus.Pending && now < ExpiresAt;
    public void Accept() => Status = InvitationStatus.Accepted;
    public void Decline() => Status = InvitationStatus.Declined;
    public void Revoke() => Status = InvitationStatus.Revoked;
    public void MarkExpired() => Status = InvitationStatus.Expired;
}

public sealed class Ticket
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string TitleSearch { get; set; } = "";
    public string Steps { get; set; } = "";
    public string Actual { get; set; } = "";
    public string Expected { get; set; } = "";
    public string FoundVersion { get; set; } = "";
    public TicketPriority Priority { get; private set; } = TicketPriority.Medium;
    public TicketStatus Status { get; private set; }
    public Guid ReporterId { get; set; }
    public UserAccount Reporter { get; set; } = null!;
    public Guid? AssigneeMembershipId { get; private set; }
    public ProjectMembership? Assignee { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public Guid? DeadlineSetById { get; private set; }
    public Guid? CanonicalOriginalId { get; private set; }
    public DateTime CreatedAt { get; set; }
    public long Version { get; private set; } = 1;
    public List<Submission> Submissions { get; } = [];

    public void Assign(ProjectMembership assignee)
    {
        Assignee = assignee;
        AssigneeMembershipId = assignee.Id;
        Status = TicketStatus.New;
        Version++;
    }

    public void Start()
    {
        Status = TicketStatus.InProgress;
        Version++;
    }

    public Submission Submit(
        Guid author,
        ResolutionType kind,
        string? reason,
        string? release,
        string? changeUrl,
        Guid? selectedDuplicate,
        DateTime now
    )
    {
        var submission = new Submission
        {
            TicketId = Id,
            ProjectId = ProjectId,
            AuthorId = author,
            AttemptNo = Submissions.Count + 1,
            SubmittedAt = now,
            Kind = kind,
            Reason = reason,
            Release = release,
            ChangeUrl = changeUrl,
            SelectedDuplicateId = selectedDuplicate
        };
        Submissions.Add(submission);
        Status = TicketStatus.OnReview;
        Version++;
        return submission;
    }

    public void Accept(Submission submission, ReviewDecision decision, Guid? canonicalOriginal = null)
    {
        submission.Accept(decision);
        CanonicalOriginalId = canonicalOriginal;
        Status = TicketStatus.Closed;
        Version++;
    }

    public void ReturnForChanges(Submission submission, ReviewDecision decision)
    {
        submission.ReturnForChanges(decision);
        Status = TicketStatus.InProgress;
        Version++;
    }

    public void ResetAfterRoleLoss(DateTime now)
    {
        Submissions.SingleOrDefault(a => a.State == SubmissionState.Pending)
            ?.Cancel("Исполнитель утратил роль разработчика или участие в проекте", now);
        AssigneeMembershipId = null;
        Assignee = null;
        Status = TicketStatus.New;
        Version++;
    }

    public void NormalizeOriginal(Guid originalId)
    {
        CanonicalOriginalId = originalId;
        Version++;
    }

    public void ChangePriority(TicketPriority priority)
    {
        Priority = priority;
        Version++;
    }

    public void SetDeadline(DateOnly date, Guid actor)
    {
        DueDate = date;
        DeadlineSetById = actor;
        Version++;
    }

    public Comment AddComment(Guid actor, string text, DateTime now) =>
        new()
        {
            TicketId = Id,
            AuthorId = actor,
            Text = text,
            CreatedAt = now
        };
}

public sealed class Submission
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid AuthorId { get; set; }
    public int AttemptNo { get; set; }
    public DateTime SubmittedAt { get; set; }
    public ResolutionType Kind { get; set; }
    public string? Reason { get; set; }
    public string? Release { get; set; }
    public string? ChangeUrl { get; set; }
    public Guid? SelectedDuplicateId { get; set; }
    public SubmissionState State { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public string? CancelReason { get; private set; }
    public ReviewDecision? Decision { get; private set; }

    public void Accept(ReviewDecision decision)
    {
        State = SubmissionState.Accepted;
        Decision = decision;
    }

    public void ReturnForChanges(ReviewDecision decision)
    {
        State = SubmissionState.Returned;
        Decision = decision;
    }

    public void Cancel(string reason, DateTime at)
    {
        State = SubmissionState.Cancelled;
        CancelReason = reason;
        CancelledAt = at;
    }
}

public sealed class ReviewDecision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubmissionId { get; set; }
    public Guid ReviewerId { get; set; }
    public bool Accepted { get; set; }
    public string? Remark { get; set; }
    public DateTime DecidedAt { get; set; }
}

public sealed class Comment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public Guid AuthorId { get; set; }
    public UserAccount Author { get; set; } = null!;
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public List<ProjectMembership> Mentions { get; } = [];
}

public sealed class AuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Guid? TicketId { get; set; }
    public Guid? ActorId { get; set; }
    public string ActorName { get; set; } = "";
    public ActorKind ActorKind { get; set; } = ActorKind.User;
    public Guid? RelatedAttemptId { get; set; }
    public DateTime OccurredAt { get; set; }
    public string Action { get; set; } = "";
    public string? Reason { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}

public sealed class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public Guid RecipientId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? TicketId { get; set; }
    public Guid? InvitationId { get; set; }
    public string Text { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; private set; }

    public void MarkRead(DateTime now) => ReadAt ??= now;
}

public sealed class EmailDelivery
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NotificationId { get; set; }
    public string Address { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? DeliveredAt { get; private set; }
    public string? LastError { get; private set; }
    public DeliveryState State { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime? NextAttemptAt { get; private set; }

    public void MarkDelivered(DateTime now)
    {
        AttemptCount++;
        DeliveredAt = now;
        State = DeliveryState.Delivered;
        LastError = null;
        NextAttemptAt = null;
    }

    public void MarkFailed(string error, DateTime now)
    {
        AttemptCount++;
        LastError = error;
        State = DeliveryState.Failed;
        NextAttemptAt = now.AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(AttemptCount, 6))));
    }
}

public sealed class Attachment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TicketId { get; set; }
    public Guid? CommentId { get; set; }
    public Guid? SubmissionId { get; set; }
    public Guid? ReviewDecisionId { get; set; }
    public Guid UploadedById { get; set; }
    public string FileName { get; set; } = "";
    public string MediaType { get; set; } = "";
    public int ByteSize { get; set; }
    public AttachmentContent Content { get; set; } = null!;
}

public sealed class AttachmentContent
{
    public Guid Id { get; set; }
    public byte[] Bytes { get; set; } = [];
}

public sealed class CommandReceipt
{
    public Guid ActorId { get; set; }
    public string Key { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public Guid? ProjectId { get; set; }
    public bool RequiresMembership { get; set; }
    public string Result { get; set; } = "";
}
