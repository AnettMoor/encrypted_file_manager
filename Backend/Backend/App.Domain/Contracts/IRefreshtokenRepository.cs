using App.Domain.Identity;

namespace App.Domain.Contracts;

public interface IRefreshTokenRepository
{
    // Delete expired refresh tokens for the given user.
    // Handles InMemory provider gracefully (no-op when ExecuteDeleteAsync is not supported).
    Task<int> DeleteExpiredTokensAsync(Guid userId);
    
    // Add a new refresh token and persist it.
    Task<AppRefreshToken> CreateAsync(AppRefreshToken token);
    
    // Load valid (non-expired) refresh tokens for a user that match the given token value
    // (either as current or previous refresh token).
    Task<IList<AppRefreshToken>> GetValidTokensForUserAsync(Guid userId, string refreshToken);
    
    // Load refresh tokens matching the given token value for a user (for logout).
    Task<IList<AppRefreshToken>> GetTokensByValueAsync(Guid userId, string refreshToken);

    // Remove a refresh token.
    void Remove(AppRefreshToken token);
    
    // Persist all pending changes.
    Task<int> SaveChangesAsync();
    
    // Delete all refresh tokens for the given user (e.g. on deactivation or company change).
    Task DeleteAllForUserAsync(Guid userId);
}