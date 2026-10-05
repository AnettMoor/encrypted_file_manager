namespace App.Application;

// Well-known HTTP header names used across the application layers.
// Centralised here so that both infrastructure services and web middleware
// can reference the same constants without creating circular dependencies.
public static class HttpHeaders
{
    // Header used to propagate a per-request correlation identifier.
    // Set by <c>CorrelationIdMiddleware</c> and read by services for structured logging.
    public const string CorrelationId = "X-Correlation-Id";
}
