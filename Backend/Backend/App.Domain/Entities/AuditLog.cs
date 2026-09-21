using Base.Contracts.Domain;
using Base.Domain;

namespace App.Domain.Entities;

public class AuditLog : BaseEntity
{
    public Guid Id { get; set; }
    public Guid AppUserId { get; set; }
    
    public string EntityName { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    
    public DateTime DateTime { get; set; }
    public string? Action { get; set; }
    public string? IpAddress { get; set; }
    
    public string? BeforeAction { get; set; }
    public string? AfterAction { get; set; }
    
    public string? Details { get; set; }
}

