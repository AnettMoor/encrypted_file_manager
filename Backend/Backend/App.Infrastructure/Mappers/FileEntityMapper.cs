using App.Domain.Entities;
using Base.Infrastructure.Contracts;

namespace App.Infrastructure.Mappers;

public class FileEntityMapper : IBaseMapper<FileEntity, FileEntity>
{
    public FileEntity? Map(FileEntity? entity) => entity;
}
