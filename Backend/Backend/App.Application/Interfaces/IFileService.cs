using App.Application.DTOs;

namespace App.Application.Interfaces;

public interface IFileService
{
    Task<FileResponseDto?> GetByIdAsync(Guid id, Guid appUserId);

    Task<IEnumerable<FileResponseDto>> SearchByNameAsync(
        string searchTerm,
        Guid appUserId);

    Task<IEnumerable<FileResponseDto>> GetAllAsync(
        Guid appUserId);

    Task<IEnumerable<FileResponseDto>> GetAllDeletedAsync(
        Guid appUserId);

    Task<FileResponseDto> CreateAsync(
        Guid appUserId,
        string fileName,
        byte[] fileContent,
        string contentType,
        string storageKey,
        string createdBy);

    Task<FileResponseDto> UpdateAsync(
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

    /// <summary>
    /// Downloads and decrypts a file owned by the given user.
    /// Returns null if the file does not exist or the user does not own it.
    /// </summary>
    Task<(byte[] DecryptedBytes, string ContentType, string FileName)?> DownloadAsync(
        Guid id,
        Guid appUserId);
}
