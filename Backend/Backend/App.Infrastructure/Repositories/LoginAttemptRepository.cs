using App.Domain.Contracts;
using App.Domain.Entities;

namespace App.Infrastructure.Repositories;

public class LoginAttemptRepository : ILoginAttemptRepository
{
    private readonly AppDbContext _context;

    public LoginAttemptRepository(AppDbContext context)
    {
        _context = context;
    }

    public void Add(LoginAttempt attempt)
    {
        _context.LoginAttempts.Add(attempt);
    }

    public async Task<int> SaveChangesAsync()
    {
        return await _context.SaveChangesAsync();
    }
}
