using App.Application.DTOs;
using App.Domain.DTOs;

namespace App.Application.Interfaces;

public interface IAuditService
{
    Task LogAsync(AuditLogDto log);
    Task<IEnumerable<AuditLogDto>> GetLogsForUserAsync(Guid userId, int page = 1, int pageSize = 50);
    Task<IEnumerable<AuditLogDto>> GetLogsForEntityAsync(Guid userId, string entityName, Guid entityId);
    

    // Logs an audit entry from middleware without requiring direct DbContext access.
    Task LogRequestAuditAsync(AuditRequestDto auditRequest);
    
    // Gets a JSON snapshot of an entity's current state for audit "old values" tracking.
    Task<string?> GetEntitySnapshotAsync(string entityName, Guid entityId);
}