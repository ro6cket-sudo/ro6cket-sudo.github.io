using System.Security.Claims;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Auth;

public static class ClaimsPrincipalExtensions
{
    public static UserProfileDto ToUserProfile(this ClaimsPrincipal user)
    {
        var idValue = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(idValue, out var userId))
        {
            throw new InvalidOperationException("Authenticated user is missing a valid NameIdentifier claim.");
        }

        return new UserProfileDto(
            Id: userId,
            Username: user.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
            FullName: user.FindFirstValue(SessionAuthenticationHandler.FullNameClaimType) ?? string.Empty,
            Email: user.FindFirstValue(ClaimTypes.Email) ?? string.Empty
        );
    }
}
