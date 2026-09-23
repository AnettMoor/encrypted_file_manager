using App.Application.Interfaces;

namespace App.Application.Services;

public class TenantService : ITenantService
{
    private readonly ICurrentUserProvider _currentUserProvider;
    private readonly IRequestContextProvider _requestContextProvider;

    private Guid? _currentTenantId;

    public TenantService(
        ICurrentUserProvider currentUserProvider,
        IRequestContextProvider requestContextProvider)
    {
        _currentUserProvider = currentUserProvider;
        _requestContextProvider = requestContextProvider;
    }

    public Guid? GetCurrentTenantId()
    {
        if (_currentTenantId.HasValue)
            return _currentTenantId;

        // 1. Explicit tenant header, e.g. from Vue/SPA
        var headerTenantId =
            _requestContextProvider.GetHeaderValue("X-Tenant-Id");

        if (Guid.TryParse(headerTenantId, out var tenantId))
        {
            _currentTenantId = tenantId;
            return tenantId;
        }

        // 2. Persisted tenant cookie
        var cookieValue =
            _requestContextProvider.GetCookieValue("SelectedTenantId");

        if (Guid.TryParse(cookieValue, out var cookieTenantId))
        {
            _currentTenantId = cookieTenantId;
            return cookieTenantId;
        }

        // 3. Tenant ID from authenticated user's JWT claims
        if (_currentUserProvider.IsAuthenticated())
        {
            var tenantClaim =
                _currentUserProvider.GetClaimValue("tenantId");

            if (Guid.TryParse(tenantClaim, out var claimTenantId))
            {
                _currentTenantId = claimTenantId;
                return claimTenantId;
            }
        }

        return null;
    }

    public void SetCurrentTenant(Guid tenantId)
    {
        _currentTenantId = tenantId;

        _requestContextProvider.SetCookie(
            "SelectedTenantId",
            tenantId.ToString(),
            expiryDays: 30,
            httpOnly: true);
    }

    public Guid? GetCurrentUserId()
    {
        return _currentUserProvider.GetCurrentUserId();
    }

    public string? GetCurrentTenantSlug()
    {
        var path = _requestContextProvider.GetRequestPath();

        if (string.IsNullOrWhiteSpace(path))
            return null;

        var match = System.Text.RegularExpressions.Regex.Match(
            path,
            @"^/([a-z0-9-]+)(?:/|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        return match.Success
            ? match.Groups[1].Value
            : null;
    }

    public Task<Guid?> ResolveTenantIdFromSlugAsync(string slug)
    {
        // There are no companies/tenant records to resolve anymore.
        // Tenant IDs must come from the request context or user claims.
        return Task.FromResult<Guid?>(null);
    }

    public Task<Guid?> ResolveTenantIdFromHostAsync(string host)
    {
        // There are no company/tenant records to resolve anymore.
        return Task.FromResult<Guid?>(null);
    }
}