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
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Services;

// Infrastructure implementation of <see cref="App.Application.Interfaces.IAuthService"/>.
// Lives in Infrastructure because it depends on ASP.NET Identity (UserManager, SignInManager)
// and IConfiguration for JWT settings.
public class AuthService : App.Application.Interfaces.IAuthService
{
    // Failed logins are throttled per (username, client IP) before the account-wide Identity
    // lockout kicks in, so an attacker cannot lock a victim out from their own IP (A07).
    private const int MaxFailuresPerUsernameAndIp = 5;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);

    // Used to run a password hash on paths that have no real user, so response time does not
    // reveal whether a username exists or is locked (A07).
    private static readonly AppUser DummyUser = new();
    private static string? _dummyPasswordHash;

    private readonly UserManager<AppUser> _userManager;
    private readonly SignInManager<AppUser> _signInManager;
    private readonly IConfiguration _configuration;
    private readonly IRefreshTokenRepository _refreshTokenRepo;
    private readonly ILoginAttemptRepository _loginAttemptRepo;
    private readonly ILogger<AuthService> _logger;
    private readonly ISecurityEventLogger _securityLogger;
    private readonly IRequestContextProvider _requestContext;
    private readonly IMemoryCache _cache;

    public AuthService(
        UserManager<AppUser> userManager,
        SignInManager<AppUser> signInManager,
        IConfiguration configuration,
        IRefreshTokenRepository refreshTokenRepo,
        ILoginAttemptRepository loginAttemptRepo,
        ILogger<AuthService> logger,
        ISecurityEventLogger securityLogger,
        IRequestContextProvider requestContext,
        IMemoryCache cache)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _configuration = configuration;
        _refreshTokenRepo = refreshTokenRepo;
        _loginAttemptRepo = loginAttemptRepo;
        _logger = logger;
        _securityLogger = securityLogger;
        _requestContext = requestContext;
        _cache = cache;
    }

    public async Task<JwtAuthResult> RegisterAsync(
        string username, string password, int expiresInSeconds)
    {
        var sourceIp = _requestContext.GetClientIpAddress() ?? "unknown";
        var correlationId = _requestContext.GetHeaderValue(HttpHeaders.CorrelationId);

        // Validate the password BEFORE checking whether the username exists. Otherwise a weak
        // password gives 400 for new usernames and 409 for existing ones, which lets anyone
        // enumerate accounts without creating any (A07).
        var passwordErrors = new List<IdentityError>();
        foreach (var validator in _userManager.PasswordValidators)
        {
            var validation = await validator.ValidateAsync(
                _userManager, new AppUser { UserName = username }, password);
            if (!validation.Succeeded)
                passwordErrors.AddRange(validation.Errors);
        }

        if (passwordErrors.Count > 0)
        {
            _securityLogger.LogAuthEvent(
                "RegisterFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "PasswordPolicyFailed");

            return JwtAuthResult.Fail(AuthErrorType.RegistrationFailed,
                string.Join(" ", passwordErrors.Select(e => e.Description)));
        }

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

        var appUser = new AppUser { UserName = username };

        var result = await _userManager.CreateAsync(appUser, password);
        if (!result.Succeeded)
        {
            // A concurrent registration can still hit the unique index; Identity's message
            // for that names the username, so map it to the generic error.
            var isDuplicate = result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.DuplicateUserName));

            _securityLogger.LogAuthEvent(
                "RegisterFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: isDuplicate ? "UsernameAlreadyExists" : "IdentityValidationFailed");

            if (isDuplicate)
                return JwtAuthResult.Fail(AuthErrorType.UserAlreadyExists, "Registration failed");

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

        var refreshToken = await _refreshTokenRepo.IssueAsync(appUser.Id);
        var jwt = await GenerateJwtAsync(appUser, expiresInSeconds);
        return JwtAuthResult.Success(jwt, refreshToken);
    }


    public async Task<JwtAuthResult> LoginAsync(string username, string password, int expiresInSeconds)
    {
        var sourceIp = _requestContext.GetClientIpAddress() ?? "unknown";
        var correlationId = _requestContext.GetHeaderValue(HttpHeaders.CorrelationId);

        // Keyed on the submitted name (not the user ID) so unknown and existing usernames are
        // throttled identically and the throttle itself does not reveal which accounts exist.
        var throttleKey = $"login-failures:{_userManager.NormalizeName(username)}:{sourceIp}";
        if (_cache.TryGetValue(throttleKey, out int recentFailures) &&
            recentFailures >= MaxFailuresPerUsernameAndIp)
        {
            VerifyDummyPassword(password);

            _securityLogger.LogAuthEvent(
                "LoginFailure",
                userId: null,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "ThrottledUsernameAndIp");

            return JwtAuthResult.Fail(AuthErrorType.InvalidCredentials, "User/Password problem");
        }

        var appUser = await _userManager.FindByNameAsync(username);
        if (appUser == null)
        {
            VerifyDummyPassword(password);
            RecordLoginFailure(throttleKey);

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
            VerifyDummyPassword(password);
            RecordLoginFailure(throttleKey);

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

        // lockoutOnFailure: true — Identity increments AccessFailedCount and triggers the
        // account-wide lockout (configured in Program.cs) at the threshold.
        var result = await _signInManager.CheckPasswordSignInAsync(appUser, password, lockoutOnFailure: true);

        if (result.IsLockedOut)
        {
            RecordLoginFailure(throttleKey);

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
            RecordLoginFailure(throttleKey);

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

        _cache.Remove(throttleKey);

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

        var refreshToken = await _refreshTokenRepo.IssueAsync(appUser.Id);

        var jwt = await GenerateJwtAsync(appUser, expiresInSeconds);
        return JwtAuthResult.Success(jwt, refreshToken);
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

        var storedToken = await _refreshTokenRepo.FindAsync(appUser.Id, refreshToken);

        if (storedToken == null)
        {
            _securityLogger.LogAuthEvent(
                "TokenRefreshFailure",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "NoValidRefreshToken");

            return JwtAuthResult.Fail(AuthErrorType.InvalidRefreshToken, "Refresh token not found");
        }

        // Every refresh token is single-use. A consumed token coming back means two parties
        // hold it, which is a strong indicator of theft, however many rotations ago it was used.
        // Per spec: revoke ALL refresh tokens for this user and force re-authentication.
        if (storedToken.ConsumedAt != null)
        {
            // Do NOT log the token value itself.
            _securityLogger.LogAuthEvent(
                "TokenTheftDetected",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "RotatedTokenReused_AllTokensRevoked");

            await _refreshTokenRepo.RevokeAllForUserAsync(appUser.Id);

            return JwtAuthResult.Fail(AuthErrorType.InvalidRefreshToken, "Refresh token already used");
        }

        if (storedToken.ExpirationDT <= DateTime.UtcNow)
        {
            _securityLogger.LogAuthEvent(
                "TokenRefreshFailure",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "RefreshTokenExpired");

            return JwtAuthResult.Fail(AuthErrorType.InvalidRefreshToken, "Refresh token expired");
        }

        var newRefreshToken = await _refreshTokenRepo.RotateAsync(storedToken);

        if (newRefreshToken == null)
        {
            // Another request rotated the same token between our read and our write: the same
            // token was presented twice at once, so treat it exactly like reuse.
            _securityLogger.LogAuthEvent(
                "TokenTheftDetected",
                userId: appUser.Id,
                correlationId: correlationId,
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "ConcurrentRotation_AllTokensRevoked");

            await _refreshTokenRepo.RevokeAllForUserAsync(appUser.Id);

            return JwtAuthResult.Fail(AuthErrorType.InvalidRefreshToken, "Refresh token already used");
        }

        var newJwt = await GenerateJwtAsync(appUser, expiresInSeconds);

        _securityLogger.LogAuthEvent(
            "TokenRefreshSuccess",
            userId: appUser.Id,
            correlationId: correlationId,
            sourceIp: sourceIp,
            outcome: "Success");

        return JwtAuthResult.Success(newJwt, newRefreshToken);
    }

    public async Task<LogoutResult> LogoutAsync(Guid userId, string refreshToken)
    {
        var sourceIp = _requestContext.GetClientIpAddress() ?? "unknown";
        var correlationId = _requestContext.GetHeaderValue(HttpHeaders.CorrelationId);

        // Do NOT log the token value
        var deleteCount = await _refreshTokenRepo.RevokeAsync(userId, refreshToken);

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

    // Spends the same time as a real password check on paths that have no password to check.
    private void VerifyDummyPassword(string password)
    {
        var hasher = _userManager.PasswordHasher;
        _dummyPasswordHash ??= hasher.HashPassword(DummyUser, Guid.NewGuid().ToString());
        hasher.VerifyHashedPassword(DummyUser, _dummyPasswordHash, password);
    }

    private void RecordLoginFailure(string throttleKey)
    {
        var failures = _cache.TryGetValue(throttleKey, out int current) ? current + 1 : 1;
        _cache.Set(throttleKey, failures, FailureWindow);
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
