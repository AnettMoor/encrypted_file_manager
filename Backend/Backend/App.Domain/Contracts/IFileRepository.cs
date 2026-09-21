using Base.Infrastructure.Contracts;

namespace App.Domain.Contracts;

public class IFileRepository : IBaseRepository<File>
{
    Task<File?> GetByNameAsync(string name);
    Task<IEnumerable<File>> SearchAsync(string? searchTerm);
    Task<File?> GetByIdTrackingAsync(Guid id);
}