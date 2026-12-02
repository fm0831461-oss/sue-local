using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolElections.DTOs;
using SchoolElections.Services;

namespace SchoolElections.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private const string TooManyAttemptsMessage = "Too many login attempts. Please try again later.";

    private readonly IStudentService _students;
    private readonly ITokenService _tokenService;
    private readonly ILoginThrottle _throttle;

    public AuthController(
        IStudentService students,
        ITokenService tokenService,
        ILoginThrottle throttle)
    {
        _students = students;
        _tokenService = tokenService;
        _throttle = throttle;
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return BadRequest(new { message = "Email and password are required." });

        if (_throttle.IsThrottled(request.Email, out var retryAfterSeconds))
        {
            Response.Headers.RetryAfter = retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = TooManyAttemptsMessage });
        }

        var user = await _students.AuthenticateAsync(request.Email, request.Password);
        if (user == null)
        {
            if (_throttle.RecordFailure(request.Email, out var blockedRetrySeconds))
            {
                Response.Headers.RetryAfter = blockedRetrySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return StatusCode(StatusCodes.Status429TooManyRequests, new { message = TooManyAttemptsMessage });
            }
            return Unauthorized(new { message = "Invalid email or password." });
        }

        _throttle.Clear(request.Email);

        if (user.Role == "Student" && await _students.IsBlockedAsync(user.UserId))
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "You are marked absent today, so you can't take part. Please contact your class admin." });

        // A teacher manages exactly one class resolved from ReviewerSupervisorClassAssignment.
        if (user.Role == "Admin" && user.HasMultipleClasses)
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "You are assigned to multiple classes. Please contact the election admin to assign a single class." });

        if (user.Role == "Admin" && user.ClassId == null)
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "You are not assigned to a class yet. Please contact the election admin." });

        return Ok(new LoginResponseDto
        {
            Token = _tokenService.GenerateToken(user, user.Role == "Admin" ? user.ClassId : null),
            Role = user.Role,
            ClassId = user.ClassId,
            ClassName = user.ClassName,
            FullName = user.FullName
        });
    }
}
