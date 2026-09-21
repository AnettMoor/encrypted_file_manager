using App.Application.DTOs;
using App.Application.Interfaces;

namespace App.Application.Services;

public class FileService : IFileService
{
    public async Task<FileDto?> GetByIdAsync(Guid id)
    {
        var aircraft = await FileRepository.GetByIdWithIncludesAsync(id);
        
        if (File == null)
            return null;
        
        return MapToDto(File);
    }
}