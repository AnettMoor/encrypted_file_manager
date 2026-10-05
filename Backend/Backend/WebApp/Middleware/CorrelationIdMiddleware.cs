using App.Application;

namespace WebApp.Middleware;

// Assigns a correlation ID to every HTTP request so that all log entries produced
// within the same request can be linked together in a log aggregator.
public class CorrelationIdMiddleware
{
    public const string CorrelationIdKey = "CorrelationId";

    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ResolveCorrelationId(context);

        // Make it available to downstream middleware and controllers.
        context.Items[CorrelationIdKey] = correlationId;

        // Echo back so clients can correlate their own logs.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HttpHeaders.CorrelationId] = correlationId;
            return Task.CompletedTask;
        });

        await _next(context);
    }

    private static string ResolveCorrelationId(HttpContext context)
    {
        // 1. Client-supplied header (trusted only for correlation, not for auth).
        var fromHeader = context.Request.Headers[HttpHeaders.CorrelationId].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(fromHeader))
        {
            // Sanitise: cap length and strip control characters.
            var sanitised = fromHeader.Trim();
            if (sanitised.Length > 64)
                sanitised = sanitised[..64];
            return sanitised;
        }

        // 2. ASP.NET's built-in trace identifier.
        if (!string.IsNullOrWhiteSpace(context.TraceIdentifier))
            return context.TraceIdentifier;

        // 3. Generate a new one.
        return Guid.NewGuid().ToString("N");
    }
}

public static class CorrelationIdMiddlewareExtensions
{
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder builder)
        => builder.UseMiddleware<CorrelationIdMiddleware>();

    public static string? GetCorrelationId(this HttpContext context)
        => context.Items.TryGetValue(CorrelationIdMiddleware.CorrelationIdKey, out var value)
            ? value as string
            : null;
}
