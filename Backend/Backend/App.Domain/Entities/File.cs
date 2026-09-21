using Base.Domain;

namespace App.Domain.Entities;

public class File : BaseEntity, ISoftDelete
{
    // Soft delete
    public string? DeletedBy { get; set; }
    public DateTime? DeletedAt { get; set; }
    
    public bool IsDeleted => DeletedAt.HasValue;
    
    public void SoftDelete(string deletedBy)
    {
        DeletedBy = deletedBy;
        DeletedAt = DateTime.UtcNow;
    }

    public void Restore()
    {
        DeletedBy = null;
        DeletedAt = null;
    }
}