namespace StudentTracker.Models;

public enum InvitationStatus { Pending, Accepted, Declined, Revoked, Expired }
public enum SubmissionState { Pending, Accepted, Returned, Cancelled }
public enum DeliveryState { Pending, Delivered, Failed }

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
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string? Description { get; set; }
    public string SoftwareVersion { get; set; } = "";
    public string GitRemoteUrl { get; set; } = "";
    public Guid LeaderMembershipId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int NextTicketNumber { get; set; }
    public long Version { get; set; }
    public List<ProjectMembership> Members { get; } = [];
}

public sealed class ProjectMembership
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public List<ProjectRole> Roles { get; set; } = [];
    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }
}

public sealed class Invitation
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public Guid SenderId { get; set; }
    public UserAccount Sender { get; set; } = null!;
    public Guid RecipientId { get; set; }
    public UserAccount Recipient { get; set; } = null!;
    public List<ProjectRole> Roles { get; set; } = [];
    public DateTime SentAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public InvitationStatus Status { get; set; }
}

public sealed class Ticket
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string TitleSearch { get; set; } = "";
    public string Steps { get; set; } = "";
    public string Actual { get; set; } = "";
    public string Expected { get; set; } = "";
    public string FoundVersion { get; set; } = "";
    public TicketPriority Priority { get; set; }
    public TicketStatus Status { get; set; }
    public Guid ReporterId { get; set; }
    public UserAccount Reporter { get; set; } = null!;
    public Guid? AssigneeMembershipId { get; set; }
    public ProjectMembership? Assignee { get; set; }
    public DateOnly? DueDate { get; set; }
    public Guid? DeadlineSetById { get; set; }
    public Guid? CanonicalOriginalId { get; set; }
    public DateTime CreatedAt { get; set; }
    public long Version { get; set; }
    public List<Submission> Submissions { get; } = [];
}

public sealed class Submission
{
    public Guid Id { get; set; }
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
    public SubmissionState State { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public ReviewDecision? Decision { get; set; }
}

public sealed class ReviewDecision
{
    public Guid Id { get; set; }
    public Guid SubmissionId { get; set; }
    public Guid ReviewerId { get; set; }
    public bool Accepted { get; set; }
    public string? Remark { get; set; }
    public DateTime DecidedAt { get; set; }
}

public sealed class Comment
{
    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid AuthorId { get; set; }
    public UserAccount Author { get; set; } = null!;
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public List<ProjectMembership> Mentions { get; } = [];
}

public sealed class AuditEvent
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? TicketId { get; set; }
    public Guid? ActorId { get; set; }
    public string ActorName { get; set; } = "";
    public string ActorKind { get; set; } = "";
    public Guid? RelatedAttemptId { get; set; }
    public DateTime OccurredAt { get; set; }
    public string Action { get; set; } = "";
    public string? Reason { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}

public sealed class Notification
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Guid RecipientId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? TicketId { get; set; }
    public Guid? InvitationId { get; set; }
    public string Text { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
}

public sealed class EmailDelivery
{
    public Guid Id { get; set; }
    public Guid NotificationId { get; set; }
    public string Address { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public string? LastError { get; set; }
    public DeliveryState State { get; set; }
    public int AttemptCount { get; set; }
    public DateTime? NextAttemptAt { get; set; }
}

public sealed class Attachment
{
    public Guid Id { get; set; }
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
