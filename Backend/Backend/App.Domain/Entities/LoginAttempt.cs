using App.Domain.Identity;
using Base.Domain;

namespace App.Domain.Entities;

public class LoginAttempt : BaseEntity
{
    public Guid AppUserId { get; set; }
    public AppUser? User { get; set; }
    
    public DateTime TimeStamp { get; set; }
    public string? IpAddress { get; set; }
    public string? OutCome { get; set; }
    public string? ErrorMessage { get; set; }
}