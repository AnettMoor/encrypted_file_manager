using App.Application.DTOs;

namespace App.Application.Interfaces;

public interface IFileService
{
    Task<FileDto?> GetByIdAsync(Guid id);
    Task<IEnumerable<FileDto>> GetAllAsync(Guid AppUserId);
    Task<IEnumerable<FileDto>> GetAllDeletedAsync(Guid AppUserId);
    Task<IEnumerable<FileDto>> SearchAsync(FileDto search);
    Task<FileDto> CreateAsync(CreateFileDto dto, Guid companyId, string createdBy);
    Task<FileDto> UpdateAsync(Guid id, UpdateFileDto dto, Guid companyId, string updatedBy);
    Task DeleteAsync(Guid id, Guid companyId, string deletedBy);
    Task RestoreAsync(Guid id, Guid companyId, string restoredBy);
    Task<IEnumerable<FileDto>> GetAvailableAsync(DateTime start, DateTime end, string? location = null);

}