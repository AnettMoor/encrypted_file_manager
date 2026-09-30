using Microsoft.AspNetCore.Identity;

namespace App.Domain.Identity;

public class AppUser : IdentityUser<Guid>
{
    
    
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    
    public ICollection<AppRefreshToken>? RefreshTokens { get; set; }
    
}