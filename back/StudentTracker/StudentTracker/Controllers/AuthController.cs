using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using StudentTracker.Auth;
using StudentTracker.Models.DTOs;
using StudentTracker.Services;

namespace StudentTracker.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController(AuthService authService) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var result = await authService.RegisterAsync(request, ct);
        return ToActionResult(result, StatusCodes.Status201Created);
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var result = await authService.LoginAsync(request, ct);
        return ToActionResult(result, StatusCodes.Status200OK);
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshTokenRequest? request,
        CancellationToken ct)
    {
        var token = SessionAuthenticationHandler.ExtractBearerToken(Request.Headers.Authorization)
            ?? request?.Token;

        var result = await authService.RefreshAsync(token, ct);
        return ToActionResult(result, StatusCodes.Status200OK);
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var token = SessionAuthenticationHandler.ExtractBearerToken(Request.Headers.Authorization);
        await authService.LogoutAsync(token, ct);
        return NoContent();
    }

    private ActionResult<AuthResponse> ToActionResult(AuthResult result, int successStatusCode)
    {
        if (result.Succeeded && result.Response is not null)
        {
            return StatusCode(successStatusCode, result.Response);
        }

        return result.ErrorKind switch
        {
            AuthErrorKind.Conflict => Conflict(new { message = result.ErrorMessage }),
            AuthErrorKind.Unauthorized => Unauthorized(new { message = result.ErrorMessage }),
            _ => BadRequest(new { message = result.ErrorMessage })
        };
    }
}
