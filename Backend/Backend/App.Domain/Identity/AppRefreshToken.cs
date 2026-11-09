using System.ComponentModel.DataAnnotations;
using Base.Domain;

namespace App.Domain.Identity;

// One row per issued refresh token. Rotation consumes the row and issues a new one, so every
// token is single-use; presenting a consumed token again is treated as theft.
public class AppRefreshToken : BaseEntity
{
    // SHA-256 (hex) of the token. The plaintext value only exists in the client's cookie,
    // so a database leak does not hand out usable refresh tokens (A04).
    [MaxLength(64)]
    public string TokenHash { get; set; } = default!;
    public DateTime ExpirationDT { get; set; } = DateTime.UtcNow.AddDays(7);

    // Set when the token is rotated. Kept until expiry so later reuse can be detected.
    public DateTime? ConsumedAt { get; set; }

    // Optimistic concurrency token: two requests rotating the same token cannot both succeed.
    [ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();

    public Guid AppUserId { get; set; }
    public AppUser? AppUser { get; set; }
}
