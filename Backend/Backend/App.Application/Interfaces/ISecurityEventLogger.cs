namespace App.Application.Interfaces;

// Structured security event logger for authentication events, access-control failures,
// and file operations. 

public interface ISecurityEventLogger
{
    // ── Authentication events ────────────────────────────────────────────────
       void LogAuthEvent(
        string eventType,
        Guid? userId,
        string? correlationId,
        string sourceIp,
        string outcome,
        string? detail = null);

    // ── Access-control failures ──────────────────────────────────────────────
    void LogAccessControlFailure(
        string resource,
        Guid? userId,
        string? correlationId,
        string sourceIp,
        int statusCode,
        string? reason = null);

    // ── File operations ──────────────────────────────────────────────────────
    void LogFileOperation(
        string operation,
        Guid fileId,
        Guid userId,
        string? correlationId,
        string sourceIp,
        string outcome,
        long? fileSizeBytes = null);

    // Upload refused before anything was stored. fileId is set when an existing file was
    // being replaced. Reason is a category only; never pass the filename or content.
    void LogFileUploadRejected(
        string operation,
        Guid? fileId,
        Guid userId,
        string? correlationId,
        string sourceIp,
        string reason);
}
