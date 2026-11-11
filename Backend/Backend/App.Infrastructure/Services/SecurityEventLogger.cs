using App.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Services;


public sealed class SecurityEventLogger : ISecurityEventLogger
{
    private readonly ILogger<SecurityEventLogger> _logger;

    // Maximum length for free-text fields to prevent log injection / oversized entries.
    private const int MaxFieldLength = 200;

    public SecurityEventLogger(ILogger<SecurityEventLogger> logger)
    {
        _logger = logger;
    }

    // ── Authentication events ────────────────────────────────────────────────
    public void LogAuthEvent(
        string eventType,
        Guid? userId,
        string? correlationId,
        string sourceIp,
        string outcome,
        string? detail = null)
    {
        // Determine log level: failures and security-sensitive events are Warning.
        var level = outcome.Equals("Success", StringComparison.OrdinalIgnoreCase)
            ? LogLevel.Information
            : LogLevel.Warning;

        _logger.Log(
            level,
            // Named properties become structured fields in JSON-capable sinks.
            "SecurityEvent {EventCategory} {EventType} | UserId={UserId} CorrelationId={CorrelationId} SourceIp={SourceIp} Outcome={Outcome} Detail={Detail}",
            "Authentication",
            Sanitize(eventType),
            userId?.ToString() ?? "anonymous",
            Sanitize(correlationId) ?? "none",
            Sanitize(sourceIp),
            Sanitize(outcome),
            Sanitize(detail) ?? string.Empty);
    }

    // ── Access-control failures ──────────────────────────────────────────────
    public void LogAccessControlFailure(
        string resource,
        Guid? userId,
        string? correlationId,
        string sourceIp,
        int statusCode,
        string? reason = null)
    {
        _logger.LogWarning(
            "SecurityEvent {EventCategory} {EventType} | UserId={UserId} CorrelationId={CorrelationId} SourceIp={SourceIp} Resource={Resource} StatusCode={StatusCode} Reason={Reason}",
            "AccessControl",
            "AccessDenied",
            userId?.ToString() ?? "anonymous",
            Sanitize(correlationId) ?? "none",
            Sanitize(sourceIp),
            Sanitize(resource),
            statusCode,
            Sanitize(reason) ?? string.Empty);
    }

    // ── File operations ──────────────────────────────────────────────────────
    public void LogFileOperation(
        string operation,
        Guid fileId,
        Guid userId,
        string? correlationId,
        string sourceIp,
        string outcome,
        long? fileSizeBytes = null)
    {
        var level = outcome.Equals("Success", StringComparison.OrdinalIgnoreCase)
            ? LogLevel.Information
            : LogLevel.Warning;

        _logger.Log(
            level,
            "SecurityEvent {EventCategory} {EventType} | UserId={UserId} FileId={FileId} CorrelationId={CorrelationId} SourceIp={SourceIp} Outcome={Outcome} FileSizeBytes={FileSizeBytes}",
            "FileOperation",
            Sanitize(operation),
            userId.ToString(),
            fileId.ToString(),
            Sanitize(correlationId) ?? "none",
            Sanitize(sourceIp),
            Sanitize(outcome),
            fileSizeBytes?.ToString() ?? "unknown");
    }

    public void LogFileUploadRejected(
        string operation,
        Guid? fileId,
        Guid userId,
        string? correlationId,
        string sourceIp,
        string reason)
    {
        _logger.LogWarning(
            "SecurityEvent {EventCategory} {EventType} | UserId={UserId} FileId={FileId} CorrelationId={CorrelationId} SourceIp={SourceIp} Outcome={Outcome} Reason={Reason}",
            "FileOperation",
            Sanitize(operation),
            userId.ToString(),
            fileId?.ToString() ?? "none",
            Sanitize(correlationId) ?? "none",
            Sanitize(sourceIp),
            "Rejected",
            Sanitize(reason));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────
    private static string? Sanitize(string? value)
    {
        if (value is null) return null;

        // Remove characters that could inject fake log lines.
        var clean = value
            .Replace("\r", string.Empty)
            .Replace("\n", string.Empty);

        return clean.Length > MaxFieldLength
            ? clean[..MaxFieldLength]
            : clean;
    }
}
