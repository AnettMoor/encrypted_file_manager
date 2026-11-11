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
    /// Permanently deletes a file from the user's trash: the encrypted bytes on disk and the
    /// database row (with its nonce and tag) are both removed.
    /// </summary>
    Task PurgeAsync(
        Guid id,
        Guid appUserId);

    /// <summary>
    /// Permanently deletes every file in the user's trash. Returns the IDs of the purged files.
    /// </summary>
    Task<IReadOnlyList<Guid>> PurgeAllDeletedAsync(
        Guid appUserId);

    /// <summary>
    /// Downloads and decrypts a file owned by the given user.
    /// Returns null if the file does not exist or the user does not own it.
    /// </summary>
    Task<(byte[] DecryptedBytes, string ContentType, string FileName)?> DownloadAsync(
        Guid id,
        Guid appUserId);
}
