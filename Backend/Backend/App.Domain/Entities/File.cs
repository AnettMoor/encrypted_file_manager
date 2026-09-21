using Base.Domain;

namespace App.Domain.Entities;

public class File : BaseEntity, ISoftDelete
{
    public string? DeletedBy { get; set; }
    public DateTime? DeletedAt { get; set; }
    public bool IsDeleted { get; }
    public void SoftDelete(string deletedBy)
    {
        throw new NotImplementedException();
    }

    public void Restore()
    {
        throw new NotImplementedException();
    }
}