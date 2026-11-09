using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Application.DTOs;
using App.Application.Interfaces;
using App.Application;

namespace WebApp.Middleware;

/// <summary>
/// Middleware to automatically log all API requests for audit trail.
/// Logs entity changes, user actions, and request details.
/// </summary>
public class AuditLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AuditLoggingMiddleware> _logger;

    // HTTP methods that represent write operations
    private static readonly HashSet<string> WriteMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "POST", "PUT", "PATCH", "DELETE"
    };

    // Paths to exclude from audit logging
    private static readonly HashSet<string> ExcludedPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/health",
        "/swagger"
    };

    // Auth endpoints (login, register, refresh-token, logout) return JWTs in the response body,
    // so their bodies must never be captured into the audit trail. Matches any API version.
    private static readonly Regex AuthPathPattern =
        new(@"^/api/v\d+(\.\d+)?/auth(/|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public AuditLoggingMiddleware(
        RequestDelegate next,
        ILogger<AuditLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IAuditService auditService,
        ISecurityEventLogger securityLogger)
    {
        // Skip if path is excluded
        var path = context.Request.Path.Value?.ToLowerInvariant() ?? "";
        if (ShouldSkipAudit(path))
        {
            await _next(context);
            return;
        }

        // Read-only requests and auth endpoints are never audited, so their response bodies
        // (file downloads up to 25 MB, JWTs) are not buffered — only 401/403 events are logged.
        if (!WriteMethods.Contains(context.Request.Method) || AuthPathPattern.IsMatch(path))
        {
            await _next(context);
            LogAccessControlFailureIfDenied(context, securityLogger);
            return;
        }

        // Store the start time for duration calculation
        var startTime = DateTime.UtcNow;

        // Routing has already run, so the target entity and ID come from route data.
        var (entityName, entityId, action) = ResolveAuditTarget(context);

        // The "before" snapshot must be taken before the request changes the entity.
        // It is only persisted if the request succeeds (which implies the ownership check passed).
        string? oldValues = null;
        if ((action == "Updated" || action == "Deleted") && entityId != Guid.Empty)
        {
            oldValues = await auditService.GetEntitySnapshotAsync(entityName, entityId);
        }

        // Capture the original response body
        var originalBody = context.Response.Body;
        using var memStream = new MemoryStream();
        context.Response.Body = memStream;

        try
        {
            await _next(context);
        }
        finally
        {
            // Get response body
            memStream.Position = 0;
            var responseBody = await new StreamReader(memStream).ReadToEndAsync();
            memStream.Position = 0;
            await memStream.CopyToAsync(originalBody);

            var statusCode = context.Response.StatusCode;

            LogAccessControlFailureIfDenied(context, securityLogger);

            // Log if it's a successful write operation
            if (statusCode >= 200 && statusCode < 300)
            {
                // A created entity's ID is only known from the response body.
                if (entityId == Guid.Empty && action == "Created")
                    entityId = ExtractIdFromResponse(responseBody);

                await LogAuditAsync(
                    context,
                    auditService,
                    entityName,
                    entityId,
                    action,
                    oldValues,
                    startTime);
            }
        }
    }

    // Emit structured access-control failure log for 401/403 responses.
    private static void LogAccessControlFailureIfDenied(
        HttpContext context,
        ISecurityEventLogger securityLogger)
    {
        var statusCode = context.Response.StatusCode;
        if (statusCode is not (401 or 403))
            return;

        Guid? userId = null;
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var claim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrEmpty(claim) && Guid.TryParse(claim, out var parsed))
                userId = parsed;
        }

        var correlationId = context.Items.TryGetValue(CorrelationIdMiddleware.CorrelationIdKey, out var corrObj)
            ? corrObj as string
            : context.Request.Headers[HttpHeaders.CorrelationId].FirstOrDefault();

        securityLogger.LogAccessControlFailure(
            resource: context.Request.Path.Value ?? "unknown",
            userId: userId,
            correlationId: correlationId,
            sourceIp: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            statusCode: statusCode,
            reason: statusCode == 401 ? "Unauthenticated" : "Forbidden");
    }

    private bool ShouldSkipAudit(string path)
    {
        foreach (var excluded in ExcludedPaths)
        {
            if (path.StartsWith(excluded, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private async Task LogAuditAsync(
        HttpContext context,
        IAuditService auditService,
        string entityName,
        Guid entityId,
        string action,
        string? oldValues,
        DateTime startTime)
    {
        try
        {
            // Extract user ID if authenticated
            Guid? userId = null;
            if (context.User.Identity?.IsAuthenticated == true)
            {
                var userIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!string.IsNullOrEmpty(userIdClaim) && Guid.TryParse(userIdClaim, out var parsed))
                {
                    userId = parsed;
                }
            }

            // Extract tenant ID from header or context
            Guid? tenantId = null;
            var tenantIdHeader = context.Request.Headers["X-Tenant-Id"].FirstOrDefault();
            if (!string.IsNullOrEmpty(tenantIdHeader) && Guid.TryParse(tenantIdHeader, out var parsedTenant))
            {
                tenantId = parsedTenant;
            }

            // Request and response bodies are never persisted: file responses carry the decrypted
            // filename, which must only ever be stored encrypted in the Files table (A04).
            // The response body is read only to find the created entity's ID.
            // Entity snapshots contain ciphertext and metadata only.
            string? newValues = null;

            // Calculate duration
            var duration = DateTime.UtcNow - startTime;

            var auditRequest = new AuditRequestDto
            {
                UserId = userId,
                EntityName = entityName,
                EntityId = entityId,
                Action = action,
                OldValues = oldValues,
                NewValues = newValues,
                IpAddress = context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                Details = $"Method: {context.Request.Method}, Path: {context.Request.Path}, Duration: {duration.TotalMilliseconds}ms"
            };

            await auditService.LogRequestAuditAsync(auditRequest);

            _logger.LogDebug(
                "Audit log created: {Action} on {EntityName} {EntityId} by User {UserId}",
                action, entityName, entityId, userId);
        }
        catch (Exception ex)
        {
            // Don't fail the request if audit logging fails
            _logger.LogError(ex, "Failed to create audit log for {Path}", context.Request.Path);
        }
    }
    
    // Maps controller names to the entity names that IAuditService understands for snapshots.
    private static readonly Dictionary<string, string> EntityNamesByController =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Files"] = "FileEntity"
        };

    // Resolves the audited entity from route data (controller, {id}) and the action from the
    // HTTP method, instead of guessing from the URL shape or the response body.
    private static (string entityName, Guid entityId, string action) ResolveAuditTarget(HttpContext context)
    {
        var controller = context.GetRouteValue("controller") as string;
        var routeAction = context.GetRouteValue("action") as string;

        var entityName = controller == null
            ? "Unknown"
            : EntityNamesByController.GetValueOrDefault(controller, controller);

        var entityId = Guid.TryParse(context.GetRouteValue("id")?.ToString(), out var id)
            ? id
            : Guid.Empty;

        var action = string.Equals(routeAction, "Restore", StringComparison.OrdinalIgnoreCase)
            ? "Restored"
            : context.Request.Method.ToUpperInvariant() switch
            {
                "POST" => "Created",
                "PUT" or "PATCH" => "Updated",
                "DELETE" => "Deleted",
                _ => "Unknown"
            };

        return (entityName, entityId, action);
    }

    private static Guid ExtractIdFromResponse(string responseBody)
    {
        if (string.IsNullOrEmpty(responseBody))
            return Guid.Empty;

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty("id", out var idElement) &&
                   idElement.TryGetGuid(out var responseId)
                ? responseId
                : Guid.Empty;
        }
        catch (JsonException)
        {
            return Guid.Empty;
        }
    }
}

/// <summary>
/// Extension methods for adding AuditLoggingMiddleware to the pipeline.
/// </summary>
public static class AuditLoggingMiddlewareExtensions
{
    /// <summary>
    /// Adds the AuditLoggingMiddleware to the application pipeline.
    /// This middleware automatically logs all write operations (POST, PUT, PATCH, DELETE).
    /// </summary>
    /// <param name="builder">The application builder.</param>
    /// <returns>The application builder for chaining.</returns>
    public static IApplicationBuilder UseAuditLogging(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<AuditLoggingMiddleware>();
    }
}