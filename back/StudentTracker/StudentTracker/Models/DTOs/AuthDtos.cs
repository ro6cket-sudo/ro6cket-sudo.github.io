namespace StudentTracker.Models.DTOs;

public record RegisterRequest(
    string Username,
    string FullName,
    string Email,
    string Password
);

public record LoginRequest(
    string Login,
    string Password
);

public record RefreshTokenRequest(
    string? Token = null
);

public record AuthResponse(
    string Token,
    DateTime ExpiresAt,
    int RefreshBeforeSeconds,
    UserProfileDto User
);
