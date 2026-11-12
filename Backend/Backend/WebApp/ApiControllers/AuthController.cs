using App.Application.DTOs;
using App.Application.Interfaces;
using Base.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApp.Filters;
using WebApp.Middleware;

namespace WebApp.ApiControllers;

[ApiController]
[Route("api/v{version:apiVersion}/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ILogger<AuthController> _logger;
    private readonly IConfiguration _configuration;
    private readonly ISecurityEventLogger _securityLogger;

    // JWT access token lifetime in seconds (default: 10 minutes)
    private const int JwtExpiresInSeconds = 600;

    public AuthController(
        IAuthService authService,
        ILogger<AuthController> logger,
        IConfiguration configuration,
        ISecurityEventLogger securityLogger)
    {
        _authService = authService;
        _logger = logger;
        _configuration = configuration;
        _securityLogger = securityLogger;
    }

    // POST: api/v1/auth/register
    // Rate-limited to 20 requests per 15 minutes per IP (A07: account enumeration, mass sign-up)
    [HttpPost("register")]
    [EnableRateLimiting("RegisterPolicy")]
    public async Task<ActionResult<JwtResponseDto>> Register(
        [FromBody] RegisterRequestDto dto)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var result = await _authService.RegisterAsync(
            dto.Username,
            dto.Password,
            JwtExpiresInSeconds);

        if (!result.Succeeded)
        {
            // Keep generic message only for UserAlreadyExists to prevent user enumeration (A07).
            // Password validation errors are safe to expose — they are not user-enumeration vectors.
            if (result.ErrorType == AuthErrorType.UserAlreadyExists)
                return Conflict(new { message = "Registration failed." });

            return BadRequest(new { message = result.ErrorMessage });
        }

        SetRefreshTokenCookie(result.RefreshToken!);

        return Ok(new JwtResponseDto { Jwt = result.Jwt! });
    }

    // POST: api/v1/auth/login
    // Rate-limited to 10 requests per minute per IP (A07: Authentication Failures)
    [HttpPost("login")]
    [EnableRateLimiting("LoginPolicy")]
    [LogInvalidLoginRequest]
    public async Task<ActionResult<JwtResponseDto>> Login(
        [FromBody] RegisterRequestDto.LoginRequestDto dto)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var result = await _authService.LoginAsync(
            dto.Username,
            dto.Password,
            JwtExpiresInSeconds);

        if (!result.Succeeded)
        {
            // Generic error message for all failures — do not reveal whether the account
            // is locked, the username exists, or the password is wrong (A07).
            return Unauthorized(new { message = "Invalid credentials." });
        }

        SetRefreshTokenCookie(result.RefreshToken!);

        return Ok(new JwtResponseDto { Jwt = result.Jwt! });
    }

    // POST: api/v1/auth/refresh-token
    [HttpPost("refresh-token")]
    public async Task<ActionResult<JwtResponseDto>> RefreshToken(
        [FromBody] RegisterRequestDto.RefreshTokenRequestDto dto)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        // Prefer refresh token from HttpOnly cookie; fall back to body for compatibility
        var refreshToken = Request.Cookies["RefreshToken"] ?? dto.RefreshToken;

        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            // Log the missing-cookie case here because AuthService is not called.
            _securityLogger.LogAuthEvent(
                "TokenRefreshFailure",
                userId: null,
                correlationId: HttpContext.GetCorrelationId(),
                sourceIp: HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                outcome: "Failure",
                detail: "MissingRefreshTokenCookie");

            return Unauthorized(new { message = "Refresh token is required." });
        }

        var result = await _authService.RefreshTokenAsync(
            dto.Jwt,
            refreshToken,
            JwtExpiresInSeconds);

        if (!result.Succeeded)
            return Unauthorized(new { message = "Token refresh failed." });

        SetRefreshTokenCookie(result.RefreshToken!);

        return Ok(new JwtResponseDto { Jwt = result.Jwt! });
    }

    // POST: api/v1/auth/logout
    [HttpPost("logout")]
    [Authorize(AuthenticationSchemes = Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme)]
    public async Task<IActionResult> Logout()
    {
        var userId = User.GetUserId();
        if (userId == null)
            return Unauthorized();

        var refreshToken = Request.Cookies["RefreshToken"];
        if (string.IsNullOrWhiteSpace(refreshToken))
            return BadRequest(new { message = "Refresh token cookie is missing." });

        await _authService.LogoutAsync(userId.Value, refreshToken);

        // Clear the refresh token cookie
        Response.Cookies.Delete("RefreshToken", new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict
        });

        return NoContent();
    }

    // ──────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────

    private void SetRefreshTokenCookie(string refreshToken)
    {
        Response.Cookies.Append("RefreshToken", refreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Expires = DateTimeOffset.UtcNow.AddDays(7)
        });
    }
}

// Response DTO containing only the JWT access token.
/// The refresh token is delivered via HttpOnly cookie, not in the response body.
public class JwtResponseDto
{
    public string Jwt { get; set; } = default!;
}
