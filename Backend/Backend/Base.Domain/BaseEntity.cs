using Base.Contracts.Domain;

namespace Base.Domain;

public abstract class BaseEntity : BaseEntity<Guid>, IBaseEntity
{
    public BaseEntity()
    {
        Id = Guid.NewGuid();
    }
    
    public DateTime? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public abstract class BaseEntity<TKey> : IBaseEntity<TKey> 
    where TKey : IEquatable<TKey>
{
    public virtual TKey Id { get; set; } = default!;
}