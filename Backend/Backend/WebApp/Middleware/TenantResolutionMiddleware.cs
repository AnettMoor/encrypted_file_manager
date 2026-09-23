using App.Application.Interfaces;

namespace WebApp.Middleware;

public class TenantResolutionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<TenantResolutionMiddleware> _logger;

    private static readonly HashSet<string> ExcludedPathPrefixes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "/api/",
            "/swagger",
            "/health",
            "/lib/",
            "/css/",
            "/js/",
            "/images/",
            "/favicon.ico",
            "/bookings/",
            "/aircraft/",
            "/airports/",
            "/maintenance/",
            "/reviews/",
            "/user/",
            "/admin/",
            "/home/",
            "/identity/"
        };

    private static readonly HashSet<string> ExcludedExactPaths =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "/",
            "/home",
            "/bookings",
            "/aircraft",
            "/airports",
            "/maintenance",
            "/reviews",
            "/user",
            "/admin",
            "/identity",
            "/account/login",
            "/account/logout",
            "/account/register"
        };

    public TenantResolutionMiddleware(
        RequestDelegate next,
        ILogger<TenantResolutionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITenantService tenantService)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        if (ShouldSkipResolution(path))
        {
            await _next(context);
            return;
        }

        // Tenant already resolved
        if (context.Request.Headers.ContainsKey("X-Tenant-Id"))
        {
            await _next(context);
            return;
        }

        // Try tenant from current request/user context
        var currentTenantId = tenantService.GetCurrentTenantId();

        if (currentTenantId.HasValue)
        {
            SetTenant(context, currentTenantId.Value);

            await _next(context);
            return;
        }

        // Try to resolve tenant from URL
        var slug = ExtractSlugFromPath(path);

        if (!string.IsNullOrWhiteSpace(slug))
        {
            _logger.LogDebug(
                "Extracted tenant slug '{Slug}' from path '{Path}'",
                slug,
                path);

            var tenantId =
                await tenantService.ResolveTenantIdFromSlugAsync(slug);

            if (tenantId.HasValue)
            {
                SetTenant(context, tenantId.Value);

                _logger.LogDebug(
                    "Resolved tenant slug '{Slug}' to TenantId '{TenantId}'",
                    slug,
                    tenantId.Value);
            }
            else
            {
                _logger.LogDebug(
                    "Could not resolve tenant slug '{Slug}'",
                    slug);
            }
        }

        await _next(context);
    }

    private static void SetTenant(
        HttpContext context,
        Guid tenantId)
    {
        context.Items["TenantId"] = tenantId;
        context.Request.Headers["X-Tenant-Id"] =
            tenantId.ToString();
    }

    private static bool ShouldSkipResolution(string path)
    {
        if (ExcludedExactPaths.Contains(path))
            return true;

        foreach (var prefix in ExcludedPathPrefixes)
        {
            if (path.StartsWith(
                    prefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ExtractSlugFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        if (path.StartsWith(
                "/api",
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var segments = path
            .TrimStart('/')
            .Split(
                '/',
                StringSplitOptions.RemoveEmptyEntries);

        if (segments.Length == 0)
            return null;

        var firstSegment = segments[0];

        return IsValidSlugFormat(firstSegment)
            ? firstSegment
            : null;
    }

    private static bool IsValidSlugFormat(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug) ||
            slug.Length < 2 ||
            slug.Length > 50)
        {
            return false;
        }

        if (slug.StartsWith('-') ||
            slug.EndsWith('-'))
        {
            return false;
        }

        return slug.All(c =>
            char.IsLower(c) ||
            char.IsDigit(c) ||
            c == '-');
    }
}

public static class TenantResolutionMiddlewareExtensions
{
    public static IApplicationBuilder UseTenantResolution(
        this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<TenantResolutionMiddleware>();
    }
}