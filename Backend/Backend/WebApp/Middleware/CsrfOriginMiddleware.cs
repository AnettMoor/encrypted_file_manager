using App.Application.Interfaces;

namespace WebApp.Middleware;

// CSRF defence for the API (A01: Broken Access Control).
// API auth uses Bearer tokens, which browsers never attach automatically, but the
// refresh-token endpoint is cookie-authenticated and same-site origins on other ports
// (e.g. http://localhost:8000) still receive SameSite cookies. Browsers always send the
// Origin header on cross-origin state-changing requests, so rejecting any unsafe request
// whose Origin (or Referer) is not in the allowlist blocks forged requests before they
// reach authentication. Requests with neither header come from non-browser clients
// (curl, server-to-server), which cannot carry a victim's cookies and are allowed through.
public class CsrfOriginMiddleware
{
    private static readonly HashSet<string> SafeMethods =
        new(StringComparer.OrdinalIgnoreCase) { "GET", "HEAD", "OPTIONS", "TRACE" };

    private readonly RequestDelegate _next;
    private readonly HashSet<string> _allowedOrigins;

    public CsrfOriginMiddleware(RequestDelegate next, IEnumerable<string> allowedOrigins)
    {
        _next = next;
        _allowedOrigins = new HashSet<string>(
            allowedOrigins.Select(NormaliseOrigin),
            StringComparer.OrdinalIgnoreCase);
    }

    public async Task InvokeAsync(HttpContext context, ISecurityEventLogger securityLogger)
    {
        if (SafeMethods.Contains(context.Request.Method) ||
            !context.Request.Path.StartsWithSegments("/api"))
        {
            await _next(context);
            return;
        }

        var origin = ResolveRequestOrigin(context.Request);

        if (origin != null && !IsAllowed(origin, context.Request))
        {
            securityLogger.LogAccessControlFailure(
                resource: $"{context.Request.Method} {context.Request.Path}",
                userId: null,
                correlationId: context.GetCorrelationId(),
                sourceIp: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                statusCode: StatusCodes.Status403Forbidden,
                reason: $"CsrfOriginRejected: {origin}");

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Cross-site request rejected." });
            return;
        }

        await _next(context);
    }

    // 1. Origin header (sent by all modern browsers on cross-origin POST/PUT/DELETE).
    // 2. Referer as fallback for older browsers. "null" origins (sandboxed iframes,
    //    file://) are kept as the literal "null" so they are rejected.
    private static string? ResolveRequestOrigin(HttpRequest request)
    {
        var origin = request.Headers.Origin.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(origin))
            return origin.Trim();

        var referer = request.Headers.Referer.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(referer) &&
            Uri.TryCreate(referer, UriKind.Absolute, out var refererUri))
            return refererUri.GetLeftPart(UriPartial.Authority);

        return null;
    }

    private bool IsAllowed(string origin, HttpRequest request)
    {
        var normalised = NormaliseOrigin(origin);
        if (_allowedOrigins.Contains(normalised))
            return true;

        // Same-origin requests to the API host itself (e.g. Swagger UI).
        var self = NormaliseOrigin($"{request.Scheme}://{request.Host}");
        return string.Equals(normalised, self, StringComparison.OrdinalIgnoreCase);
    }

    // Lower-cases and drops default ports so "https://localhost:443" == "https://localhost".
    private static string NormaliseOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
            return origin;
        return uri.IsDefaultPort
            ? $"{uri.Scheme}://{uri.Host}".ToLowerInvariant()
            : $"{uri.Scheme}://{uri.Host}:{uri.Port}".ToLowerInvariant();
    }
}

public static class CsrfOriginMiddlewareExtensions
{
    public static IApplicationBuilder UseCsrfOriginCheck(
        this IApplicationBuilder builder, IEnumerable<string> allowedOrigins)
        => builder.UseMiddleware<CsrfOriginMiddleware>(allowedOrigins);
}
