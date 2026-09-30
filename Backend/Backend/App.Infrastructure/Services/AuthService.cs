using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using App.Domain.Contracts;
using App.Domain.DTOs;
using App.Domain.Entities;
using App.Domain.Identity;
using App.Infrastructure;
using Base.Helpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Services;

// Infrastructure implementation of <see cref="IAuthService"/>.
// Lives in Infrastructure because it depends on ASP.NET Identity (UserManager, SignInManager)
// and IConfiguration for JWT settings.
public class AuthService : IAuthService
{
    private readonly UserManager<AppUser> _userManager;
    private readonly SignInManager<AppUser> _signInManager;
    private readonly IConfiguration _configuration;
    private readonly IRefreshTokenRepository _refreshTokenRepo;
    private readonly AppDbContext _dbContext;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<AppUser> userManager,
        SignInManager<AppUser> signInManager,
        IConfiguration configuration,
        IRefreshTokenRepository refreshTokenRepo,
        AppDbContext dbContext,
        ILogger<AuthService> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _configuration = configuration;
        _refreshTokenRepo = refreshTokenRepo;
        _dbContext = dbContext;
        _logger = logger;
    }
    
    public async Task<JwtAuthResult> RegisterAsync(
        string username, string password, int expiresInSeconds)
    {
        // Check if user already exists
        var existingUser = await _userManager.FindByNameAsync(username);
        if (existingUser != null)
        {
            _logger.LogWarning("Registration attempt for already-registered username");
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
            var errors = string.Join(" ", result.Errors.Select(e => e.Description));
            return JwtAuthResult.Fail(AuthErrorType.RegistrationFailed, errors);
        }

        // Add the Normal Identity role
        var roleResult = await _userManager.AddToRoleAsync(appUser, "Normal");
        if (!roleResult.Succeeded)
        {
            return JwtAuthResult.Fail(AuthErrorType.RegistrationFailed,
                roleResult.Errors.First().Description);
        }

        // Re-fetch user to get generated data
        appUser = await _userManager.FindByNameAsync(username);
        if (appUser == null)
        {
            _logger.LogWarning("User not found after registration");
            return JwtAuthResult.Fail(AuthErrorType.UserNotFound,
                "User not found after registration");
        }

        var jwt = await GenerateJwtAsync(appUser, expiresInSeconds);
        return JwtAuthResult.Success(jwt, refreshToken.RefreshToken);
    }


    public async Task<JwtAuthResult> LoginAsync(string username, string password, int expiresInSeconds)
    {
        var appUser = await _userManager.FindByNameAsync(username);
        if (appUser == null)
        {
            // Generic message to prevent user enumeration (A07)
            _logger.LogWarning("Login failed: user not found");
            return JwtAuthResult.Fail(AuthErrorType.InvalidCredentials, "User/Password problem");
        }

        // Check if the account is already locked out before attempting password check.
        // Return the same generic error as a wrong password to prevent lockout enumeration (A07).
        if (await _userManager.IsLockedOutAsync(appUser))
        {
            _logger.LogWarning("Login blocked: account locked for user {UserId}", appUser.Id);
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

            _logger.LogWarning(
                "Account locked after failed attempts for user {UserId} until {LockoutEnd}",
                appUser.Id, randomLockoutEnd);
            await LogLoginAttemptAsync(appUser.Id, success: false, errorMessage: "Account locked out");

            // Return the same generic error — do not reveal that the account is locked (A07)
            return JwtAuthResult.Fail(AuthErrorType.InvalidCredentials, "User/Password problem");
        }

        if (!result.Succeeded)
        {
            _logger.LogWarning("Login failed: wrong password for user {UserId}", appUser.Id);

            // Log failed login attempt
            await LogLoginAttemptAsync(appUser.Id, success: false, errorMessage: "Invalid password");

            return JwtAuthResult.Fail(AuthErrorType.InvalidCredentials, "User/Password problem");
        }

        // Log successful login attempt
        await LogLoginAttemptAsync(appUser.Id, success: true);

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
        // Parse JWT
        JwtSecurityToken? jwtToken;
        try
        {
            jwtToken = new JwtSecurityTokenHandler().ReadJwtToken(jwt);
            if (jwtToken == null)
            {
                return JwtAuthResult.Fail(AuthErrorType.InvalidToken, "No token");
            }
        }
        catch (Exception)
        {
            return JwtAuthResult.Fail(AuthErrorType.InvalidToken, "No token");
        }

        // Validate JWT signature (ignoring expiration)
        if (!IdentityHelpers.ValidateJWT(
                jwt,
                _configuration.GetValue<string>("JWT:Key")!,
                _configuration.GetValue<string>("JWT:Issuer")!,
                _configuration.GetValue<string>("JWT:Audience")!))
        {
            return JwtAuthResult.Fail(AuthErrorType.InvalidToken, "JWT validation fail");
        }

        var username = jwtToken.Claims.FirstOrDefault(x => x.Type == ClaimTypes.Name)?.Value;
        if (username == null)
        {
            return JwtAuthResult.Fail(AuthErrorType.InvalidToken, "No username in jwt");
        }

        var appUser = await _userManager.FindByNameAsync(username);
        if (appUser == null)
        {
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
                // Token was previously valid but has been rotated — possible theft detected
                _logger.LogWarning(
                    "Possible refresh token theft detected for user {UserId}. Revoking all tokens.",
                    appUser.Id);

                await _refreshTokenRepo.DeleteAllForUserAsync(appUser.Id);
                await _refreshTokenRepo.SaveChangesAsync();
            }

            return JwtAuthResult.Fail(AuthErrorType.InvalidRefreshToken,
                "RefreshTokens collection is null or empty - 0");
        }

        if (validTokens.Count != 1)
        {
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

        return JwtAuthResult.Success(newJwt, existingToken.RefreshToken);
    }
    
    public async Task<LogoutResult> LogoutAsync(Guid userId, string refreshToken)
    {
        // Load matching refresh tokens
        var tokens = await _refreshTokenRepo.GetTokensByValueAsync(userId, refreshToken);

        foreach (var token in tokens)
        {
            _refreshTokenRepo.Remove(token);
        }

        var deleteCount = await _refreshTokenRepo.SaveChangesAsync();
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

    /// <summary>
    /// Persists a login attempt record for audit and rate-limiting analysis.
    /// Never logs the password or any sensitive credential.
    /// </summary>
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

            _dbContext.LoginAttempts.Add(attempt);
            await _dbContext.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // Login attempt logging must never break the authentication flow
            _logger.LogError(ex, "Failed to log login attempt for user {UserId}", userId);
        }
    }
}
