namespace StudentTracker.Models;

public enum ProjectRole
{
    Developer = 1,
    Tester = 2
}

public enum TicketStatus
{
    New,
    InProgress,
    OnReview,
    Closed
}

public enum TicketPriority
{
    Low,
    Medium,
    High,
    Critical
}

public enum ResolutionType
{
    Fixed,
    NotABug,
    Duplicate,
    CannotReproduce
}

public enum ActorKind
{
    User,
    System
}
