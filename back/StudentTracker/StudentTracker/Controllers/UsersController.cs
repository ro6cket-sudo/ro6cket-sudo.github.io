using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentTracker.Auth;
using StudentTracker.Models.DTOs;

namespace StudentTracker.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class UsersController : ControllerBase
{
    [HttpGet("me")]
    public ActionResult<UserProfileDto> GetCurrentUser()
    {
        return Ok(User.ToUserProfile());
    }
}
