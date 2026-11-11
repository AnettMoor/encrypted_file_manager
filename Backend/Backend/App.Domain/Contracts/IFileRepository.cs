using App.Domain.Entities;
using Base.Infrastructure.Contracts;

namespace App.Domain.Contracts;

public interface IFileRepository : IBaseRepository<FileEntity>
{
    Task<FileEntity?> GetByIdTrackingAsync(Guid id, Guid appUserId);
    Task<FileEntity?> GetByIdForUserTrackingAsync(Guid id, Guid appUserId);
    Task<IEnumerable<FileEntity>> GetAllAsync(Guid appUserId);
    Task<IEnumerable<FileEntity>> GetAllDeletedAsync(Guid appUserId);
    Task<FileEntity?> GetDeletedByIdTrackingAsync(Guid id, Guid appUserId);
    Task<List<FileEntity>> GetAllDeletedTrackingAsync(Guid appUserId);
}