using App.Domain.Contracts;
using App.Domain.Entities;
using Base.Infrastructure;
using Base.Infrastructure.Contracts;
using Microsoft.EntityFrameworkCore;

namespace App.Infrastructure.Repositories;

public class FileRepository
    : BaseRepository<FileEntity, FileEntity, AppDbContext>, IFileRepository
{
    public FileRepository(
        AppDbContext dbContext,
        IBaseMapper<FileEntity, FileEntity> mapper)
        : base(dbContext, mapper)
    {
    }

    public async Task<IEnumerable<FileEntity>> GetAllAsync(Guid appUserId)
    {
        return await base.AllAsync(appUserId);
    }

    public async Task<FileEntity> GetByIdTrackingAsync(Guid id)
    {
        return await RepositoryDbSet
            .AsTracking()
            .SingleAsync(x => x.Id == id);
    }

    public async Task<IEnumerable<FileEntity>> GetAllDeletedAsync(Guid appUserId)
    {
        return await RepositoryDbSet
            .AsTracking()
            .Where(x => x.AppUserId == appUserId)
            .Where(x => x.IsDeleted)
            .ToListAsync();
    }
}

