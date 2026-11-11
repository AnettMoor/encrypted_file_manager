using App.Application.DTOs;
using App.Application.Interfaces;
using App.Domain.Contracts;
using App.Domain.Entities;

namespace App.Application.Services;

public class FileService : IFileService
{
    private readonly IFileRepository _fileRepository;
    private readonly IEncryptionService _encryptionService;
    private readonly IFileStorageService _fileStorageService;

    public FileService(
        IFileRepository fileRepository,
        IEncryptionService encryptionService,
        IFileStorageService fileStorageService)
    {
        _fileRepository = fileRepository;
        _encryptionService = encryptionService;
        _fileStorageService = fileStorageService;
    }

    public async Task<FileResponseDto?> GetByIdAsync(Guid id, Guid appUserId)
    {
        var file = await _fileRepository.GetByIdForUserTrackingAsync(id, appUserId);
        return file == null ? null : MapToDto(file);
    }

    public async Task<IEnumerable<FileResponseDto>> SearchByNameAsync(
        string searchTerm,
        Guid appUserId)
    {
        var files = await _fileRepository.GetAllAsync(appUserId);

        var results = new List<FileResponseDto>();

        foreach (var file in files)
        {
            var fileName = _encryptionService.Decrypt(
                file.EncryptedFileName,
                file.FileNameNonce,
                file.FileNameTag);

            if (fileName.Contains(
                    searchTerm,
                    StringComparison.OrdinalIgnoreCase))
            {
                results.Add(MapToDto(file, fileName));
            }
        }

        return results;
    }

    public async Task<IEnumerable<FileResponseDto>> GetAllAsync(Guid appUserId)
    {
        var files = await _fileRepository.GetAllAsync(appUserId);
        return files.Select(MapToDto);
    }

    public async Task<IEnumerable<FileResponseDto>> GetAllDeletedAsync(
        Guid appUserId)
    {
        var files = await _fileRepository.GetAllDeletedAsync(appUserId);
        return files.Select(MapToDto);
    }

    public async Task<FileResponseDto> CreateAsync(
        Guid appUserId,
        string fileName,
        byte[] fileContent,
        string contentType,
        string storageKey,
        string createdBy)
    {
        var encryptedFileName =
            _encryptionService.Encrypt(fileName);

        var encryptedContent =
            _encryptionService.Encrypt(fileContent);

        var file = new FileEntity
        {
            Id = Guid.NewGuid(),

            AppUserId = appUserId,

            CreatedAt = DateTime.UtcNow,
            CreatedBy = createdBy,

            EncryptedFileName =
                encryptedFileName.Ciphertext,

            FileNameNonce =
                encryptedFileName.Nonce,

            FileNameTag =
                encryptedFileName.Tag,

            FileSize =
                fileContent.Length,

            ContentType =
                contentType,

            StorageKey =
                storageKey,

            ContentNonce =
                encryptedContent.Nonce,

            ContentTag =
                encryptedContent.Tag
        };

        // Persist encrypted file bytes to storage
        await _fileStorageService.WriteAsync(storageKey, encryptedContent.Ciphertext);

        _fileRepository.Add(file);

        await _fileRepository.SaveChangesAsync();

        return MapToDto(file, fileName);
    }

    public async Task<FileResponseDto> UpdateAsync(
        Guid id,
        Guid appUserId,
        string newFileName,
        byte[] newFileContent,
        string contentType,
        string updatedBy)
    {
        var file =
            await _fileRepository.GetByIdForUserTrackingAsync(id, appUserId);

        if (file == null)
        {
            throw new InvalidOperationException(
                "File not found");
        }

        var encryptedFileName =
            _encryptionService.Encrypt(newFileName);

        var encryptedContent =
            _encryptionService.Encrypt(newFileContent);

        // Update encrypted filename
        file.EncryptedFileName =
            encryptedFileName.Ciphertext;

        file.FileNameNonce =
            encryptedFileName.Nonce;

        file.FileNameTag =
            encryptedFileName.Tag;

        // Update file metadata
        file.FileSize =
            newFileContent.Length;

        file.ContentType =
            contentType;

        // Update encrypted content metadata
        file.ContentNonce =
            encryptedContent.Nonce;

        file.ContentTag =
            encryptedContent.Tag;

        // Update audit information
        file.UpdatedAt =
            DateTime.UtcNow;

        file.UpdatedBy =
            updatedBy;

        // Overwrite encrypted file bytes in storage
        await _fileStorageService.WriteAsync(file.StorageKey, encryptedContent.Ciphertext);

        await _fileRepository.SaveChangesAsync();

        return MapToDto(file, newFileName);
    }

    public async Task DeleteAsync(
        Guid id,
        Guid appUserId,
        string deletedBy)
    {
        var file =
            await _fileRepository.GetByIdForUserTrackingAsync(id, appUserId);

        if (file == null)
        {
            throw new InvalidOperationException(
                "File not found");
        }

        file.SoftDelete(deletedBy);

        file.UpdatedAt =
            DateTime.UtcNow;

        file.UpdatedBy =
            deletedBy;

        await _fileRepository.SaveChangesAsync();
    }

    public async Task RestoreAsync(
        Guid id,
        Guid appUserId,
        string restoredBy)
    {
        var file =
            await _fileRepository.GetDeletedByIdTrackingAsync(id, appUserId);

        if (file == null)
        {
            throw new InvalidOperationException(
                "File not found or not deleted");
        }

        file.Restore();

        file.UpdatedAt =
            DateTime.UtcNow;

        file.UpdatedBy =
            restoredBy;

        await _fileRepository.SaveChangesAsync();
    }

    // Only files already in the trash can be purged. The file on disk is removed before the row,
    // so a failed save leaves the row in the trash and the purge can simply be repeated,
    // instead of leaving ciphertext on disk that nothing points to.
    public async Task PurgeAsync(
        Guid id,
        Guid appUserId)
    {
        var file =
            await _fileRepository.GetDeletedByIdTrackingAsync(id, appUserId);

        if (file == null)
        {
            throw new InvalidOperationException(
                "File not found or not deleted");
        }

        await _fileStorageService.DeleteAsync(file.StorageKey);

        _fileRepository.Remove(file);

        await _fileRepository.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<Guid>> PurgeAllDeletedAsync(
        Guid appUserId)
    {
        var files =
            await _fileRepository.GetAllDeletedTrackingAsync(appUserId);

        foreach (var file in files)
        {
            await _fileStorageService.DeleteAsync(file.StorageKey);

            _fileRepository.Remove(file);
        }

        await _fileRepository.SaveChangesAsync();

        return files.Select(f => f.Id).ToList();
    }

    public async Task<(byte[] DecryptedBytes, string ContentType, string FileName)?> DownloadAsync(
        Guid id,
        Guid appUserId)
    {
        var file = await _fileRepository.GetByIdForUserTrackingAsync(id, appUserId);

        if (file == null)
            return null;

        // Read encrypted bytes from storage
        var encryptedBytes = await _fileStorageService.ReadAsync(file.StorageKey);

        if (encryptedBytes == null)
            return null;

        // Decrypt file content
        var decryptedBytes = _encryptionService.DecryptBytes(
            encryptedBytes,
            file.ContentNonce,
            file.ContentTag);

        // Decrypt filename
        var fileName = _encryptionService.Decrypt(
            file.EncryptedFileName,
            file.FileNameNonce,
            file.FileNameTag);

        return (decryptedBytes, file.ContentType, fileName);
    }

    // ──────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────

    /// <summary>
    /// Maps a FileEntity to a FileResponseDto, decrypting the filename.
    /// </summary>
    private FileResponseDto MapToDto(FileEntity file)
    {
        var fileName = _encryptionService.Decrypt(
            file.EncryptedFileName,
            file.FileNameNonce,
            file.FileNameTag);

        return MapToDto(file, fileName);
    }

    /// <summary>
    /// Maps a FileEntity to a FileResponseDto using an already-decrypted filename.
    /// Avoids redundant decryption when the filename is already known.
    /// </summary>
    private static FileResponseDto MapToDto(FileEntity file, string fileName)
    {
        return new FileResponseDto
        {
            Id = file.Id,
            FileName = fileName,
            FileSize = file.FileSize,
            ContentType = file.ContentType,
            CreatedAt = file.CreatedAt,
            CreatedBy = file.CreatedBy,
            UpdatedAt = file.UpdatedAt,
            IsDeleted = file.IsDeleted
        };
    }
}
