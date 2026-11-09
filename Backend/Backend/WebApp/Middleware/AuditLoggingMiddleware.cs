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

        // Do NOT capture request body — it may contain sensitive data (passwords, file content, etc.)
        var requestBody = string.Empty;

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
                await LogAuditAsync(
                    context,
                    auditService,
                    requestBody,
                    responseBody,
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
        string requestBody,
        string responseBody,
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

            // Determine entity name and action from path
            var (entityName, entityId, action) = ExtractEntityInfo(context.Request.Path.Value ?? "", requestBody, responseBody);

            // For updates, fetch the old entity via the audit service
            string? oldValues = null;
            string? newValues = null;
            
            if (action == "Updated" && entityId != Guid.Empty)
            {
                oldValues = await auditService.GetEntitySnapshotAsync(entityName, entityId);
                newValues = FormatJsonValues(requestBody);
            }
            else if (action == "Created")
            {
                newValues = FormatJsonValues(responseBody);
            }
            else if (action == "Deleted" && entityId != Guid.Empty)
            {
                oldValues = await auditService.GetEntitySnapshotAsync(entityName, entityId);
            }
            else
            {
                // Fallback to request/response body
                oldValues = GetOldValues(requestBody, action);
                newValues = GetNewValues(responseBody, action);
            }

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
    
    private static string? FormatJsonValues(string? jsonString)
    {
        if (string.IsNullOrEmpty(jsonString))
            return null;
        
        try
        {
            using var doc = JsonDocument.Parse(jsonString);
            // Remove 'id' from root level for cleaner output
            if (doc.RootElement.TryGetProperty("id", out _))
            {
                var dict = new Dictionary<string, JsonElement>();
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
                        continue;
                    dict[prop.Name] = prop.Value;
                }
                return JsonSerializer.Serialize(dict);
            }
            return JsonSerializer.Serialize(doc.RootElement);
        }
        catch
        {
            return jsonString.Length > 4000 ? jsonString[..4000] : jsonString;
        }
    }

    private static (string entityName, Guid entityId, string action) ExtractEntityInfo(
        string path, 
        string requestBody, 
        string responseBody)
    {
        var action = "Unknown"; // Default action
        
        // Try to determine action from response or request
        if (!string.IsNullOrEmpty(responseBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                // If we got here with a response, it's likely a create
                action = "Created";
            }
            catch
            {
                action = "Updated";
            }
        }

        // Try to extract entity name from path (e.g., /api/files/123 -> File)
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (segments.Length >= 3 && segments[1].Equals("api", StringComparison.OrdinalIgnoreCase))
        {
            var entityName = segments[2].TrimEnd('s'); // Remove plural (files -> file)
            
            // Try to get ID from path or response
            if (segments.Length >= 4 && Guid.TryParse(segments[3], out var id))
            {
                return (entityName, id, action);
            }

            // Try to get ID from response body
            if (!string.IsNullOrEmpty(responseBody))
            {
                try
                {
                    using var doc = JsonDocument.Parse(responseBody);
                    if (doc.RootElement.TryGetProperty("id", out var idElement) && 
                        idElement.TryGetGuid(out var responseId))
                    {
                        return (entityName, responseId, action);
                    }
                }
                catch { }
            }

            return (entityName, Guid.Empty, action);
        }

        return ("Unknown", Guid.Empty, action);
    }

    private static string? GetOldValues(string requestBody, string action)
    {
        if (action != "Updated" || string.IsNullOrEmpty(requestBody))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(requestBody);
            return JsonSerializer.Serialize(doc.RootElement);
        }
        catch
        {
            return requestBody.Length > 1000 ? requestBody[..1000] : requestBody;
        }
    }

    private static string? GetNewValues(string responseBody, string action)
    {
        if (string.IsNullOrEmpty(responseBody))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            return JsonSerializer.Serialize(doc.RootElement);
        }
        catch
        {
            return responseBody.Length > 1000 ? responseBody[..1000] : responseBody;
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