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

    public async Task<FileEntity?> GetByIdTrackingAsync(Guid id, Guid appUserId)
    {
        return await RepositoryDbSet
            .AsTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.AppUserId == appUserId);
    }

    public async Task<FileEntity?> GetByIdForUserTrackingAsync(Guid id, Guid appUserId)
    {
        return await RepositoryDbSet
            .AsTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.AppUserId == appUserId);
    }

    public async Task<IEnumerable<FileEntity>> GetAllDeletedAsync(Guid appUserId)
    {
        return await RepositoryDbSet
            .AsTracking()
            .Where(x => x.AppUserId == appUserId)
            .Where(x => x.IsDeleted)
            .ToListAsync();
    }
    
    public async Task<FileEntity?> GetDeletedByIdTrackingAsync(Guid id)
    {
        return await RepositoryDbSet
            .IgnoreQueryFilters()
            .AsTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.IsDeleted);
    }
}

