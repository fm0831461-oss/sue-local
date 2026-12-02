using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolElections.DTOs;
using SchoolElections.Services;

namespace SchoolElections.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IStudentService _students;
    private readonly ITokenService _tokenService;

    public AuthController(IStudentService students, ITokenService tokenService)
    {
        _students = students;
        _tokenService = tokenService;
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return BadRequest(new { message = "Email and password are required." });

        var user = await _students.AuthenticateAsync(request.Email, request.Password);
        if (user == null) return Unauthorized("Invalid email or password.");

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
