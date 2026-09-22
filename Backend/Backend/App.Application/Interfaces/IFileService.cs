using App.Domain.Entities;

namespace App.Application.Interfaces;

public interface IFileService
{
    Task<FileEntity?> GetByIdAsync(Guid id);
    Task<IEnumerable<FileEntity>> SearchByNameAsync(string searchTerm, Guid appUserId);
    Task<IEnumerable<FileEntity>> GetAllAsync(Guid appUserId);
    Task<IEnumerable<FileEntity>> GetAllDeletedAsync(Guid appUserId);
    Task<FileEntity> CreateAsync(Guid appUserId, string createdBy);
    Task<FileEntity> UpdateAsync(Guid id, Guid companyId, string updatedBy);
    Task DeleteAsync(Guid id, Guid companyId, string deletedBy);
    Task RestoreAsync(Guid id, Guid companyId, string restoredBy);
    Task<IEnumerable<FileEntity>> GetAvailableAsync(DateTime start, DateTime end, string? location = null);

}