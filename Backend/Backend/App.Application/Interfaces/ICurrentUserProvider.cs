namespace App.Application.Interfaces;

// Provides current user identity information without depending on HTTP infrastructure.
public interface ICurrentUserProvider
{
    // Gets the current authenticated user's ID (from NameIdentifier claim).
    Guid? GetCurrentUserId();
    
    // Gets the current user's subject identifier (from "sub" claim).
    string? GetCurrentUserSubject();
    
    // Gets the current user's display name.
    string? GetCurrentUserName();
    
    // Returns whether the current user is authenticated.
    bool IsAuthenticated();
    
    // Gets a specific claim value for the current user.
    string? GetClaimValue(string claimType);
}