using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using App.Application;
using App.Application.DTOs;
using App.Application.Interfaces;
using App.Domain.Contracts;
using App.Domain.Entities;
using App.Domain.Identity;
using Base.Helpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Services;

// Infrastructure implementation of <see cref="App.Application.Interfaces.IAuthService"/>.
// Lives in Infrastructure because it depends on ASP.NET Identity (UserManager, SignInManager)
// and IConfiguration for JWT settings.
public class AuthService : App.Application.Interfaces.IAuthService
{
    private readonly UserManager<AppUser> _userManager;
    private readonly SignInManager<AppUser> _signInManager;
    private readonly IConfiguration _configuration;
    private readonly IRefreshTokenRepository _refreshTokenRepo;
    private readonly ILoginAttemptRepository _loginAttemptRepo;
    private readonly ILogger<AuthService> _logger;
    private readonly ISecurityEventLogger _securityLogger;
    private readonly IRequestContextProvider _requestContext;

    public AuthService(
        UserManager<AppUser> userManager,
        SignInManager<AppUser> signInManager,
        IConfiguration configuration,
        IRefreshTokenRepository refreshTokenRepo,
        ILoginAttemptRepository loginAttemptRepo,
        ILogger<AuthService> logger,
        ISecurityEventLogger securityLogger,
        IRequestContextProvider requestContext)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _configuration = configuration;
        _refreshTokenRepo = refreshTokenRepo;
        _loginAttemptRepo = loginAttemptRepo;
        _logger = logger;
        _securityLogger = securityLogger;
        _requestContext = requestContext;
    }

    public async Task<JwtAuthResult> RegisterAsync(
        string username, string password, int expiresInSeconds)
    {
        var sourceIp = _requestContext.GetClientIpAddress() ?? "unknown";
        var correlationId = _requestContext.GetHeaderValue(HttpHeaders.CorrelationId);

        // Check if user already exists
        var existingUser = await _userManager.FindByNameAsync(username);
        if (existingUser != null)
        {
            // Do NOT log the username — prevents user-enumeration via log leakage (A07).
            _securityLogger.LogAuthEvent(
                "RegisterFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "UsernameAlreadyExists");

            return JwtAuthResult.Fail(AuthErrorType.UserAlreadyExists,
                "Registration failed");
        }

        // Create user with a refresh token
        var refreshToken = new AppRefreshToken();
        var appUser = new AppUser
        {
            UserName = username,
            RefreshTokens = new List<AppRefreshToken> { refreshToken }
        };
        refreshToken.AppUser = appUser;

        var result = await _userManager.CreateAsync(appUser, password);
        if (!result.Succeeded)
        {
            _securityLogger.LogAuthEvent(
                "RegisterFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "IdentityValidationFailed");

            var errors = string.Join(" ", result.Errors.Select(e => e.Description));
            return JwtAuthResult.Fail(AuthErrorType.RegistrationFailed, errors);
        }

        // Add the Normal Identity role
        var roleResult = await _userManager.AddToRoleAsync(appUser, "Normal");
        if (!roleResult.Succeeded)
        {
            _securityLogger.LogAuthEvent(
                "RegisterFailure",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "RoleAssignmentFailed");

            return JwtAuthResult.Fail(AuthErrorType.RegistrationFailed,
                roleResult.Errors.First().Description);
        }

        _securityLogger.LogAuthEvent(
            "RegisterSuccess",
            userId: appUser.Id,
            correlationId: correlationId,
            sourceIp: sourceIp,
            outcome: "Success");

        var jwt = await GenerateJwtAsync(appUser, expiresInSeconds);
        return JwtAuthResult.Success(jwt, refreshToken.RefreshToken);
    }


    public async Task<JwtAuthResult> LoginAsync(string username, string password, int expiresInSeconds)
    {
        var sourceIp = _requestContext.GetClientIpAddress() ?? "unknown";
        var correlationId = _requestContext.GetHeaderValue(HttpHeaders.CorrelationId);

        var appUser = await _userManager.FindByNameAsync(username);
        if (appUser == null)
        {
            // Generic message to prevent user enumeration (A07).
            // Do NOT log the attempted username.
            _securityLogger.LogAuthEvent(
                "LoginFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "UserNotFound");

            return JwtAuthResult.Fail(AuthErrorType.InvalidCredentials, "User/Password problem");
        }

        // Check if the account is already locked out before attempting password check.
        // Return the same generic error as a wrong password to prevent lockout enumeration (A07).
        if (await _userManager.IsLockedOutAsync(appUser))
        {
            _securityLogger.LogAuthEvent(
                "LoginFailure",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "AccountLockedPreCheck");

            await LogLoginAttemptAsync(appUser.Id, success: false, errorMessage: "Account locked out (pre-check)");
            return JwtAuthResult.Fail(AuthErrorType.InvalidCredentials, "User/Password problem");
        }

        // lockoutOnFailure: true — Identity increments AccessFailedCount and triggers lockout at the threshold
        var result = await _signInManager.CheckPasswordSignInAsync(appUser, password, lockoutOnFailure: true);

        if (result.IsLockedOut)
        {
            // Override the default lockout duration with a random window between 8 and 12 hours
            // to make timing-based enumeration harder (A07).
            var jitter = TimeSpan.FromHours(8 + Random.Shared.NextDouble() * 4);
            var randomLockoutEnd = DateTimeOffset.UtcNow.Add(jitter);
            await _userManager.SetLockoutEndDateAsync(appUser, randomLockoutEnd);

            _securityLogger.LogAuthEvent(
                "AccountLocked",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "ExceededFailedAttempts");

            await LogLoginAttemptAsync(appUser.Id, success: false, errorMessage: "Account locked out");

            // Return the same generic error — do not reveal that the account is locked (A07)
            return JwtAuthResult.Fail(AuthErrorType.InvalidCredentials, "User/Password problem");
        }

        if (!result.Succeeded)
        {
            _securityLogger.LogAuthEvent(
                "LoginFailure",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "InvalidPassword");

            // Log failed login attempt
            await LogLoginAttemptAsync(appUser.Id, success: false, errorMessage: "Invalid password");

            return JwtAuthResult.Fail(AuthErrorType.InvalidCredentials, "User/Password problem");
        }

        // Log successful login attempt
        await LogLoginAttemptAsync(appUser.Id, success: true);

        _securityLogger.LogAuthEvent(
            "LoginSuccess",
            userId: appUser.Id,
            correlationId: correlationId,
            sourceIp: sourceIp,
            outcome: "Success");

        // Clean up expired refresh tokens
        await _refreshTokenRepo.DeleteExpiredTokensAsync(appUser.Id);

        // Create new refresh token
        var refreshToken = new AppRefreshToken { AppUserId = appUser.Id };
        await _refreshTokenRepo.CreateAsync(refreshToken);

        var jwt = await GenerateJwtAsync(appUser, expiresInSeconds);
        return JwtAuthResult.Success(jwt, refreshToken.RefreshToken);
    }

    public async Task<JwtAuthResult> RefreshTokenAsync(string jwt, string refreshToken, int expiresInSeconds)
    {
        var sourceIp = _requestContext.GetClientIpAddress() ?? "unknown";
        var correlationId = _requestContext.GetHeaderValue(HttpHeaders.CorrelationId);

        // Parse JWT — do NOT log the JWT string itself
        JwtSecurityToken? jwtToken;
        try
        {
            jwtToken = new JwtSecurityTokenHandler().ReadJwtToken(jwt);
            if (jwtToken == null)
            {
                _securityLogger.LogAuthEvent(
                    "TokenRefreshFailure",
                    userId: null,
                    correlationId: correlationId,
                    sourceIp: sourceIp,
                    outcome: "Failure",
                    detail: "NullToken");

                return JwtAuthResult.Fail(AuthErrorType.InvalidToken, "No token");
            }
        }
        catch (Exception)
        {
            _securityLogger.LogAuthEvent(
                "TokenRefreshFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "MalformedToken");

            return JwtAuthResult.Fail(AuthErrorType.InvalidToken, "No token");
        }

        // Validate JWT signature (ignoring expiration)
        if (!IdentityHelpers.ValidateJWT(
                jwt,
                _configuration.GetValue<string>("JWT:Key")!,
                _configuration.GetValue<string>("JWT:Issuer")!,
                _configuration.GetValue<string>("JWT:Audience")!))
        {
            _securityLogger.LogAuthEvent(
                "TokenRefreshFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "InvalidSignature");

            return JwtAuthResult.Fail(AuthErrorType.InvalidToken, "JWT validation fail");
        }

        var username = jwtToken.Claims.FirstOrDefault(x => x.Type == ClaimTypes.Name)?.Value;
        if (username == null)
        {
            _securityLogger.LogAuthEvent(
                "TokenRefreshFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "MissingUsernameClaim");

            return JwtAuthResult.Fail(AuthErrorType.InvalidToken, "No username in jwt");
        }

        var appUser = await _userManager.FindByNameAsync(username);
        if (appUser == null)
        {
            _securityLogger.LogAuthEvent(
                "TokenRefreshFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "UserNotFound");

            return JwtAuthResult.Fail(AuthErrorType.UserNotFound, "User not found");
        }

        // Load valid refresh tokens
        var validTokens = await _refreshTokenRepo.GetValidTokensForUserAsync(appUser.Id, refreshToken);

        if (validTokens.Count == 0)
        {
            // Token not found among valid tokens — check if it was previously issued (theft detection).
            // If the presented token matches a known-but-expired previous token, it signals reuse
            // of an already-rotated token, which is a strong indicator of token theft.
            // Per spec: revoke ALL refresh tokens for this user and force re-authentication.
            var allUserTokens = await _refreshTokenRepo.GetTokensByValueAsync(appUser.Id, refreshToken);

            if (allUserTokens.Count > 0)
            {
                // Token was previously valid but has been rotated — possible theft detected.
                // Do NOT log the token value itself.
                _securityLogger.LogAuthEvent(
                    "TokenTheftDetected",
                    userId: appUser.Id,
                    correlationId: correlationId,
                    sourceIp: sourceIp,
                    outcome: "Failure",
                    detail: "RotatedTokenReused_AllTokensRevoked");

                await _refreshTokenRepo.DeleteAllForUserAsync(appUser.Id);
                await _refreshTokenRepo.SaveChangesAsync();
            }
            else
            {
                _securityLogger.LogAuthEvent(
                    "TokenRefreshFailure",
                    userId: appUser.Id,
                    correlationId: correlationId,
                    sourceIp: sourceIp,
                    outcome: "Failure",
                    detail: "NoValidRefreshToken");
            }

            return JwtAuthResult.Fail(AuthErrorType.InvalidRefreshToken,
                "RefreshTokens collection is null or empty - 0");
        }

        if (validTokens.Count != 1)
        {
            _securityLogger.LogAuthEvent(
                "TokenRefreshFailure",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "MultipleValidTokensFound");

            return JwtAuthResult.Fail(AuthErrorType.InvalidRefreshToken,
                "More than one valid refresh token found");
        }

        // Generate new JWT
        var newJwt = await GenerateJwtAsync(appUser, expiresInSeconds);

        // Rotate refresh token, keep old one valid for a short period
        var existingToken = validTokens.First();
        if (existingToken.RefreshToken == refreshToken)
        {
            existingToken.PreviousRefreshToken = existingToken.RefreshToken;
            existingToken.PreviousExpirationDT = DateTime.UtcNow.AddMinutes(1);

            existingToken.RefreshToken = Guid.NewGuid().ToString();
            existingToken.ExpirationDT = DateTime.UtcNow.AddDays(7);

            await _refreshTokenRepo.SaveChangesAsync();
        }

        _securityLogger.LogAuthEvent(
            "TokenRefreshSuccess",
            userId: appUser.Id,
            correlationId: correlationId,
            sourceIp: sourceIp,
            outcome: "Success");

        return JwtAuthResult.Success(newJwt, existingToken.RefreshToken);
    }

    public async Task<LogoutResult> LogoutAsync(Guid userId, string refreshToken)
    {
        var sourceIp = _requestContext.GetClientIpAddress() ?? "unknown";
        var correlationId = _requestContext.GetHeaderValue(HttpHeaders.CorrelationId);

        // Load matching refresh tokens — do NOT log the token value
        var tokens = await _refreshTokenRepo.GetTokensByValueAsync(userId, refreshToken);

        foreach (var token in tokens)
        {
            _refreshTokenRepo.Remove(token);
        }

        var deleteCount = await _refreshTokenRepo.SaveChangesAsync();

        _securityLogger.LogAuthEvent(
            "LogoutSuccess",
            userId: userId,
            correlationId: correlationId,
            sourceIp: sourceIp,
            outcome: "Success",
            detail: $"TokensRevoked:{deleteCount}");

        return LogoutResult.Success(deleteCount);
    }

    // ──────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────

    private async Task<string> GenerateJwtAsync(AppUser appUser, int expiresInSeconds)
    {
        var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(appUser);
        return IdentityHelpers.GenerateJwt(
            claimsPrincipal.Claims,
            _configuration.GetValue<string>("JWT:Key")!,
            _configuration.GetValue<string>("JWT:Issuer")!,
            _configuration.GetValue<string>("JWT:Audience")!,
            expiresInSeconds);
    }

    // Persists a login attempt record for audit and rate-limiting analysis.
    // Never logs the password or any sensitive credential.
    private async Task LogLoginAttemptAsync(
        Guid userId,
        bool success,
        string? errorMessage = null)
    {
        try
        {
            var attempt = new LoginAttempt
            {
                AppUserId = userId,
                TimeStamp = DateTime.UtcNow,
                OutCome = success ? "Success" : "Failure",
                ErrorMessage = success ? null : errorMessage
            };

            _loginAttemptRepo.Add(attempt);
            await _loginAttemptRepo.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // Login attempt logging must never break the authentication flow
            _logger.LogError(ex, "Failed to persist login attempt record for user {UserId}", userId);
        }
    }
}
