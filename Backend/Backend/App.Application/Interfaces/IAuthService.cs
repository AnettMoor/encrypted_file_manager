using App.Application.DTOs;

namespace App.Application.Interfaces;

// Application-layer abstraction for JWT-based authentication operations.
// Handles user registration, login, token refresh, and logout.
public interface IAuthService
{
    // Register a new user and return JWT + refresh token.
    Task<JwtAuthResult> RegisterAsync(string username, string password, int expiresInSeconds);

    // Authenticate a user by email/password and return JWT + refresh token.
    Task<JwtAuthResult> LoginAsync(string username, string password, int expiresInSeconds);

    // Refresh an expired JWT using a valid refresh token. Rotates the refresh token.
    Task<JwtAuthResult> RefreshTokenAsync(string jwt, string refreshToken, int expiresInSeconds);

    // Logout a user by deleting their refresh tokens.
    Task<LogoutResult> LogoutAsync(Guid userId, string refreshToken);
}
