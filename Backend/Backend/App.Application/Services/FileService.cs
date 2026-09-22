using App.Application.Interfaces;
using App.Domain.Contracts;
using App.Domain.Entities;

namespace App.Application.Services;

public class FileService : IFileService
{
    private readonly IFileRepository _fileRepository;
    private readonly IEncryptionService _encryptionService;

    public FileService(
        IFileRepository fileRepository,
        IEncryptionService encryptionService)
    {
        _fileRepository = fileRepository;
        _encryptionService = encryptionService;
    }

    public async Task<FileEntity?> GetByIdAsync(Guid id)
    {
        var file = await _fileRepository.GetByIdTrackingAsync(id);
        
        return file;
    }

    public async Task<IEnumerable<FileEntity>> SearchByNameAsync(string searchTerm, Guid appUserId)
    {
        var files = await _fileRepository.GetAllAsync(appUserId);

        var results = new List<FileEntity>();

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
                results.Add(file);
            }
        }

        return results;
    }
    
    public async Task<IEnumerable<FileEntity>> GetAllAsync(Guid appUserId)
    {
        return await _fileRepository.GetAllAsync(appUserId);
    }
    
    public async Task<IEnumerable<FileEntity>> GetAllDeletedAsync(Guid appUserId)
    {
        return await _fileRepository.GetAllDeletedAsync(appUserId);
    }

    
    public async Task<FileEntity> CreateAsync(Guid appUserId, string fileName,
        byte[] fileContent,
        string contentType,
        string storageKey,
        string createdBy)

    {
        var encryptedFileName = _encryptionService.Encrypt(fileName);
        var encryptedContent = _encryptionService.Encrypt(fileContent);

        var file = new FileEntity
        {
            Id = Guid.NewGuid(),

            AppUserId = appUserId,

            EncryptedFileName = encryptedFileName.Ciphertext,
            FileNameNonce = encryptedFileName.Nonce,
            FileNameTag = encryptedFileName.Tag,

            FileSize = fileContent.Length,
            ContentType = contentType,

            StorageKey = storageKey,
            
            ContentNonce = encryptedContent.Nonce,
            ContentTag = encryptedContent.Tag
        };

        _fileRepository.Add(file);

        return file;
    }
    
    //updateasync
}
