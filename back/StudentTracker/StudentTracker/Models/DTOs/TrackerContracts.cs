namespace StudentTracker.Models.DTOs;

public record FileInput(string FileName, byte[] Content);

public record FileInfoDto(Guid Id, string FileName, string MediaType, int ByteSize);

public record FilesDownload(string FileName, string MediaType, byte[] Content);

public record CreateIssueRequest(
    string Title,
    string ReproductionSteps,
    string Actual,
    string Expected,
    string? DiscoveryVersion,
    TicketPriority? Priority,
    string? Deadline,
    List<FileInput>? Files
);

public record PriorityRequest(TicketPriority Priority, string Reason, long? Version);

public record DeadlineRequest(string Deadline, string? Reason, long? Version);

public record StartTicketRequest(long? Version);

public record TicketFilters(
    string? Q,
    TicketStatus? Status,
    TicketPriority? Priority,
    string? Assignee,
    string? Deadline,
    DateOnly? From,
    DateOnly? To,
    string? Sort,
    string? Direction,
    int? Page
);

public record TicketPageDto(
    IReadOnlyList<TicketListItemDto> Items,
    int Page,
    int PageSize,
    int TotalCount
);

public record CompositionRequest(List<ProjectRole>? Roles, bool Exclude, string? Confirmation);

public record ChangeRolesRequest(List<ProjectRole>? Roles, string? Confirmation);

// Roles is retained only for compatibility with existing clients and command fingerprints.
public record ExcludeMemberRequest(string? Confirmation, List<ProjectRole>? Roles = null);

public record CompositionImpact(
    Guid UserId,
    bool Exclude,
    List<ProjectRole> Roles,
    IReadOnlyList<TicketImpact> ReleasedAssignments,
    IReadOnlyList<TicketImpact> CancelledSubmissions,
    IReadOnlyList<TicketImpact> ReviewsWithoutTester,
    string Confirmation
);

public record TicketImpact(Guid Id, int Number, string Title, Guid? SubmissionId);

public record TransferRequest(Guid UserId, string Password, long? Version);

public record DeleteProjectRequest(string ExactName, long? Version);

public record CommandResult(string Message, long? Version = null);

public record ReviewResult(
    Guid Id,
    Guid SubmissionId,
    bool Approved,
    string? Remark,
    Guid ReviewerId,
    DateTime DecidedAt,
    IReadOnlyList<FileInfoDto> Files
);

public record SubmissionResult(
    Guid Id,
    int AttemptNo,
    Guid AuthorId,
    DateTime SubmittedAt,
    ResolutionType Kind,
    SubmissionState State,
    string? Reason,
    string? Release,
    string? ChangeUrl,
    Guid? SelectedDuplicateId,
    ReviewResult? Decision,
    IReadOnlyList<FileInfoDto> Files,
    string? CancelReason,
    DateTime? CancelledAt
);
