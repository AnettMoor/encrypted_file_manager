using System.Text.Json;
using App.Application.DTOs;
using App.Application.Interfaces;
using App.Domain.Entities;
using App.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Services;

public class AuditService : IAuditService
{
    private readonly AppDbContext _dbContext;
    private readonly ILogger<AuditService> _logger;

    public AuditService(AppDbContext dbContext, ILogger<AuditService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task LogAsync(AuditLogDto log)
    {
        var entity = new AuditLog
        {
            AppUserId = log.UserId ?? Guid.Empty,
            EntityName = log.EntityName,
            EntityId = log.EntityId,
            DateTime = log.Timestamp,
            Action = log.Action,
            IpAddress = log.IpAddress,
            BeforeAction = log.OldValues,
            AfterAction = log.NewValues,
            Details = log.Details
        };

        _dbContext.AuditLogs.Add(entity);
        await _dbContext.SaveChangesAsync();
    }

    public async Task<IEnumerable<AuditLogDto>> GetLogsForUserAsync(
        Guid tenantId, int page = 1, int pageSize = 50)
    {
        return await _dbContext.AuditLogs
            .AsNoTracking()
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new AuditLogDto
            {
                Id = e.Id,
                UserId = e.AppUserId,
                UserName = null,
                EntityName = e.EntityName,
                EntityId = e.EntityId,
                Action = e.Action ?? string.Empty,
                OldValues = e.BeforeAction,
                NewValues = e.AfterAction,
                Timestamp = e.DateTime,
                IpAddress = e.IpAddress ?? string.Empty,
                Details = e.Details
            })
            .ToListAsync();
    }

    public async Task<IEnumerable<AuditLogDto>> GetLogsForEntityAsync(
        Guid tenantId, string entityName, Guid entityId)
    {
        return await _dbContext.AuditLogs
            .AsNoTracking()
            .Where(e => e.EntityName == entityName && e.EntityId == entityId)
            .Select(e => new AuditLogDto
            {
                Id = e.Id,
                UserId = e.AppUserId,
                UserName = null,
                EntityName = e.EntityName,
                EntityId = e.EntityId,
                Action = e.Action ?? string.Empty,
                OldValues = e.BeforeAction,
                NewValues = e.AfterAction,
                Timestamp = e.DateTime,
                IpAddress = e.IpAddress ?? string.Empty,
                Details = e.Details
            })
            .ToListAsync();
    }

    public async Task LogRequestAuditAsync(AuditRequestDto auditRequest)
    {
        var entity = new AuditLog
        {
            AppUserId = auditRequest.UserId ?? Guid.Empty,
            EntityName = auditRequest.EntityName,
            EntityId = auditRequest.EntityId,
            DateTime = DateTime.UtcNow,
            Action = auditRequest.Action,
            IpAddress = auditRequest.IpAddress,
            BeforeAction = auditRequest.OldValues,
            AfterAction = auditRequest.NewValues,
            Details = auditRequest.Details
        };

        _dbContext.AuditLogs.Add(entity);
        await _dbContext.SaveChangesAsync();
    }

    public async Task<string?> GetEntitySnapshotAsync(
        string entityName, Guid entityId)
    {
        try
        {
            object? entity = null;

            switch (entityName)
            {
                case "FileEntity":
                    // Untracked: the snapshot is taken before the request's own service code
                    // loads and modifies the same row in this DbContext. Trashed files are
                    // included so a purge records what was permanently deleted.
                    entity = await _dbContext.Files
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .FirstOrDefaultAsync(f => f.Id == entityId);
                    break;
                default:
                    _logger.LogWarning("Entity type {EntityName} not supported for snapshot", entityName);
                    return null;
            }

            if (entity == null)
            {
                return null;
            }

            return JsonSerializer.Serialize(entity, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = false
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get snapshot for {EntityName} {EntityId}", entityName, entityId);
            return null;
        }
    }
}