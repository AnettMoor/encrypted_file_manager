using App.Domain.Entities;

namespace App.Application.Interfaces;

public interface IFileService
{
    Task<FileEntity?> GetByIdAsync(Guid id, Guid appUserId);

    Task<IEnumerable<FileEntity>> SearchByNameAsync(
        string searchTerm,
        Guid appUserId);

    Task<IEnumerable<FileEntity>> GetAllAsync(
        Guid appUserId);

    Task<IEnumerable<FileEntity>> GetAllDeletedAsync(
        Guid appUserId);

    Task<FileEntity> CreateAsync(
        Guid appUserId,
        string fileName,
        byte[] fileContent,
        string contentType,
        string storageKey,
        string createdBy);

    Task<FileEntity> UpdateAsync(
        Guid id,
        Guid appUserId,
        string newFileName,
        byte[] newFileContent,
        string contentType,
        string updatedBy);

    Task DeleteAsync(
        Guid id,
        Guid appUserId,
        string deletedBy);

    Task RestoreAsync(
        Guid id,
        Guid appUserId,
        string restoredBy);
}