using App.Domain.Identity;

namespace App.Domain.Contracts;

// Refresh tokens are stored hashed. Methods take and return plaintext token values;
// hashing happens inside the repository.
public interface IRefreshTokenRepository
{
    // Delete expired refresh tokens for the given user.
    // Handles InMemory provider gracefully (no-op when ExecuteDeleteAsync is not supported).
    Task<int> DeleteExpiredTokensAsync(Guid userId);

    // Create and persist a new refresh token. Returns the plaintext value for the cookie.
    Task<string> IssueAsync(Guid userId);

    // Load (tracked) the token row matching the given value, including consumed and expired rows.
    Task<AppRefreshToken?> FindAsync(Guid userId, string refreshToken);

    // Mark the token consumed and issue its replacement in one save. Returns the new plaintext
    // value, or null if another request rotated the same token first.
    Task<string?> RotateAsync(AppRefreshToken current);

    // Delete the token matching the given value (logout). Returns the number of rows removed.
    Task<int> RevokeAsync(Guid userId, string refreshToken);

    // Delete all refresh tokens for the given user (token theft, password change).
    Task<int> RevokeAllForUserAsync(Guid userId);
}
