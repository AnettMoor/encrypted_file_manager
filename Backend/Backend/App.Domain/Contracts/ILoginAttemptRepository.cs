using App.Domain.Entities;

namespace App.Domain.Contracts;

// Domain-layer abstraction for persisting login attempt records.
// Decouples AuthService from direct DbContext access.
public interface ILoginAttemptRepository
{
    void Add(LoginAttempt attempt);
    Task<int> SaveChangesAsync();
}
