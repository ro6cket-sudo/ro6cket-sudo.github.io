namespace StudentTracker.Models.DTOs;

public record TicketListItemDto(
    Guid Id,
    int TicketNumber,
    string Title,
    TicketStatus Status,
    TicketPriority Priority,
    Guid? AssigneeId,
    string? AssigneeName,
    DateOnly? Deadline,
    string DiscoveryVersion,
    DateTime CreatedAt,
    long Version,
    Guid AuthorId,
    string AuthorName
);

public record TicketDetailsDto(
    Guid Id,
    Guid ProjectId,
    int TicketNumber,
    string Title,
    string ReproductionSteps,
    TicketStatus Status,
    TicketPriority Priority,
    string DiscoveryVersion,
    Guid AuthorId,
    string AuthorName,
    Guid? AssigneeId,
    string? AssigneeName,
    DateOnly? Deadline,
    List<string> Attachments,
    List<TicketCommentDto> Comments,
    List<TicketHistoryItemDto> History,
    DateTime CreatedAt,
    string Actual,
    string Expected,
    Guid? DeadlineSetById,
    long Version,
    Guid? CanonicalOriginalId,
    Guid? PendingSubmissionId,
    Guid? AcceptedSubmissionId,
    IReadOnlyList<SubmissionResult> Submissions,
    IReadOnlyList<FileInfoDto> Files
);

public record AssignTicketRequest(
    Guid? AssigneeId,
    string? Reason,
    long? Version = null
);

public record SubmitReviewRequest(
    ResolutionType Resolution,
    string? ReleaseVersion,
    string? MergeRequestUrl,
    Guid? OriginalTicketId,
    string? Justification,
    List<FileInput>? Files = null,
    long? Version = null
);

public record VerifyTicketRequest(
    bool Approved,
    string? Comment,
    Guid? SubmissionId = null,
    List<FileInput>? Files = null,
    long? Version = null
);

public record AddCommentRequest(
    string Text,
    List<FileInput>? Files = null
);

public record TicketCommentDto(
    Guid Id,
    Guid AuthorId,
    string AuthorName,
    string Text,
    List<string> Attachments,
    DateTime CreatedAt,
    IReadOnlyList<Guid> MentionedUserIds,
    IReadOnlyList<FileInfoDto> Files
);

public record TicketHistoryItemDto(
    Guid Id,
    string EventDescription,
    string PerformedByName,
    DateTime Timestamp,
    string? Reason,
    Guid? ActorId,
    string ActorKind,
    Guid? RelatedAttemptId,
    string? OldValue,
    string? NewValue
);
