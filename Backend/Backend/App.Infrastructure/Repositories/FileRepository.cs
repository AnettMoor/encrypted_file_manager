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

    // Soft-deleted rows are hidden by the global query filter, so it must be bypassed here.
    // IsDeleted is a computed property EF cannot translate; filter on DeletedAt instead.
    public async Task<IEnumerable<FileEntity>> GetAllDeletedAsync(Guid appUserId)
    {
        return await RepositoryDbSet
            .IgnoreQueryFilters()
            .Where(x => x.AppUserId == appUserId)
            .Where(x => x.DeletedAt != null)
            .ToListAsync();
    }

    public async Task<FileEntity?> GetDeletedByIdTrackingAsync(Guid id, Guid appUserId)
    {
        return await RepositoryDbSet
            .IgnoreQueryFilters()
            .AsTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.AppUserId == appUserId && x.DeletedAt != null);
    }

    public async Task<List<FileEntity>> GetAllDeletedTrackingAsync(Guid appUserId)
    {
        return await RepositoryDbSet
            .IgnoreQueryFilters()
            .AsTracking()
            .Where(x => x.AppUserId == appUserId && x.DeletedAt != null)
            .ToListAsync();
    }
}

