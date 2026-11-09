using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using App.Domain.Contracts;
using App.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Repositories;

public class RefreshTokenRepository : IRefreshTokenRepository
{
    private const int TokenBytes = 32;
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromDays(7);

    private readonly AppDbContext _context;
    private readonly ILogger<RefreshTokenRepository> _logger;

    public RefreshTokenRepository(AppDbContext context, ILogger<RefreshTokenRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<int> DeleteExpiredTokensAsync(Guid userId)
    {
        // EF Core InMemory provider does not support ExecuteDeleteAsync, so skip during integration tests
        if (_context.Database.ProviderName!.Contains("InMemory"))
        {
            return 0;
        }

        var deletedRows = await _context.RefreshTokens
            .Where(t => t.AppUserId == userId && t.ExpirationDT < DateTime.UtcNow)
            .ExecuteDeleteAsync();

        _logger.LogInformation("Deleted {Count} expired refresh tokens for user {UserId}", deletedRows, userId);
        return deletedRows;
    }

    public async Task<string> IssueAsync(Guid userId)
    {
        var plaintext = AddNewToken(userId);
        await _context.SaveChangesAsync();
        return plaintext;
    }

    // Tracked: RotateAsync modifies the returned row. The DbContext defaults to NoTracking.
    public async Task<AppRefreshToken?> FindAsync(Guid userId, string refreshToken)
    {
        var hash = Hash(refreshToken);
        return await _context.RefreshTokens
            .AsTracking()
            .SingleOrDefaultAsync(t => t.AppUserId == userId && t.TokenHash == hash);
    }

    public async Task<string?> RotateAsync(AppRefreshToken current)
    {
        // Changing Version makes the UPDATE conditional on the Version that was read, so if a
        // concurrent request already rotated this token, the UPDATE matches no row and throws.
        current.ConsumedAt = DateTime.UtcNow;
        current.Version = Guid.NewGuid();

        var plaintext = AddNewToken(current.AppUserId);

        try
        {
            await _context.SaveChangesAsync();
            return plaintext;
        }
        catch (DbUpdateConcurrencyException)
        {
            _context.ChangeTracker.Clear();
            return null;
        }
    }

    public async Task<int> RevokeAsync(Guid userId, string refreshToken)
    {
        var hash = Hash(refreshToken);
        var tokens = await _context.RefreshTokens
            .AsTracking()
            .Where(t => t.AppUserId == userId && t.TokenHash == hash)
            .ToListAsync();
        _context.RefreshTokens.RemoveRange(tokens);
        return await _context.SaveChangesAsync();
    }

    // Tracked queries: the caller may already track one of these rows (FindAsync), and
    // removing an untracked copy of it would conflict with that instance.
    public async Task<int> RevokeAllForUserAsync(Guid userId)
    {
        var tokens = await _context.RefreshTokens
            .AsTracking()
            .Where(t => t.AppUserId == userId)
            .ToListAsync();
        _context.RefreshTokens.RemoveRange(tokens);
        return await _context.SaveChangesAsync();
    }

    // Adds a new token row (not yet saved) and returns its plaintext value.
    private string AddNewToken(Guid userId)
    {
        var plaintext = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

        _context.RefreshTokens.Add(new AppRefreshToken
        {
            AppUserId = userId,
            TokenHash = Hash(plaintext),
            ExpirationDT = DateTime.UtcNow.Add(TokenLifetime)
        });

        return plaintext;
    }

    // Tokens are 256-bit random values, so a fast unsalted hash is sufficient.
    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
