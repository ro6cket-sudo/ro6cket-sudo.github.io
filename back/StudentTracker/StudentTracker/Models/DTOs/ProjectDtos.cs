namespace StudentTracker.Models.DTOs;

public record ProjectListItemDto(
    Guid Id,
    string Name,
    string? Description,
    string SoftwareVersion,
    string GitRemoteUrl,
    List<ProjectRole> CurrentUserRoles,
    int OpenTicketsCount,
    int MembersCount,
    int TotalTicketsCount
);

public record ProjectDetailsDto(
    Guid Id,
    string Name,
    string? Description,
    string SoftwareVersion,
    string GitRemoteUrl,
    Guid LeaderId,
    string LeaderName,
    DateTime CreatedAt,
    int TotalTicketsCount,
    int MembersCount,
    long Version
);

public record CreateProjectRequest(
    string Name,
    string? Description,
    string SoftwareVersion,
    string GitRemoteUrl,
    List<ProjectRole> CreatorRoles
);

public record UpdateProjectRequest(
    string Name,
    string? Description,
    string SoftwareVersion,
    string GitRemoteUrl,
    long? Version = null
);
