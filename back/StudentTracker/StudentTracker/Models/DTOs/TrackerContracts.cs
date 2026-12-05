namespace StudentTracker.Models.DTOs;

public record CommandResult(string Message, long? Version = null);
