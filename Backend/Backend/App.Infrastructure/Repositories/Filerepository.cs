using App.Domain.Contracts;
using Base.Infrastructure.Contracts;

namespace App.Infrastructure.Repositories;

public class Filerepository : IBaseRepository<File, File, AppDbContext>, IFileRepository
{
    
}