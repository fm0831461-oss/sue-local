using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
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
    private readonly IMemoryCache _cache;
    private readonly int _maxFailedAttempts;
    private readonly TimeSpan _lockoutWindow;

    private sealed class FailedAttemptState
    {
        public int Count;
        public DateTimeOffset ExpiresAt;
    }

    public AuthController(
        IStudentService students,
        ITokenService tokenService,
        IMemoryCache cache,
        IConfiguration config)
    {
        _students = students;
        _tokenService = tokenService;
        _cache = cache;
        _maxFailedAttempts = Math.Max(1, config.GetValue<int?>("RateLimiting:LoginMaxFailedAttempts") ?? 5);
        var lockoutMinutes = Math.Max(1, config.GetValue<int?>("RateLimiting:LoginLockoutMinutes") ?? 15);
        _lockoutWindow = TimeSpan.FromMinutes(lockoutMinutes);
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return BadRequest(new { message = "Email and password are required." });

        var emailKey = $"login-fail:{request.Email.Trim().ToLowerInvariant()}";
        if (IsAccountThrottled(emailKey, out var retryAfterSeconds))
        {
            Response.Headers.RetryAfter = retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = TooManyAttemptsMessage });
        }

        var user = await _students.AuthenticateAsync(request.Email, request.Password);
        if (user == null)
        {
            var blockedNow = RecordFailedAttempt(emailKey, out var blockedRetrySeconds);
            if (blockedNow)
            {
                Response.Headers.RetryAfter = blockedRetrySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return StatusCode(StatusCodes.Status429TooManyRequests, new { message = TooManyAttemptsMessage });
            }
            return Unauthorized("Invalid email or password.");
        }

        _cache.Remove(emailKey);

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

    private bool IsAccountThrottled(string emailKey, out long retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        if (!_cache.TryGetValue(emailKey, out FailedAttemptState? state) || state == null)
            return false;

        lock (state)
        {
            if (state.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                _cache.Remove(emailKey);
                return false;
            }
            if (state.Count < _maxFailedAttempts) return false;
            retryAfterSeconds = Math.Max(1, (long)Math.Ceiling((state.ExpiresAt - DateTimeOffset.UtcNow).TotalSeconds));
            return true;
        }
    }

    private bool RecordFailedAttempt(string emailKey, out long retryAfterSeconds)
    {
        var now = DateTimeOffset.UtcNow;
        var state = _cache.GetOrCreate(emailKey, entry =>
        {
            var expiresAt = now.Add(_lockoutWindow);
            entry.AbsoluteExpiration = expiresAt;
            return new FailedAttemptState { Count = 0, ExpiresAt = expiresAt };
        })!;

        lock (state)
        {
            if (state.ExpiresAt <= now)
            {
                state.Count = 0;
                state.ExpiresAt = now.Add(_lockoutWindow);
                _cache.Set(emailKey, state, state.ExpiresAt);
            }
            state.Count++;
            // Allow up to _maxFailedAttempts failed 401 responses; throttle subsequent attempts.
            if (state.Count > _maxFailedAttempts)
            {
                retryAfterSeconds = Math.Max(1, (long)Math.Ceiling((state.ExpiresAt - now).TotalSeconds));
                return true;
            }
        }

        retryAfterSeconds = 0;
        return false;
    }
}
