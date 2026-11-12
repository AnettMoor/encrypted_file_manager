using App.Application.Interfaces;
using Microsoft.AspNetCore.Http;
using WebApp.Middleware;

namespace WebApp.Providers;

/// <summary>
/// ASP.NET Core implementation of IRequestContextProvider using HttpContext.
/// </summary>
public class HttpContextRequestContextProvider : IRequestContextProvider
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpContextRequestContextProvider(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public string? GetClientIpAddress()
    {
        return _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    }

    public string? GetHeaderValue(string headerName)
    {
        return _httpContextAccessor.HttpContext?.Request.Headers[headerName].FirstOrDefault();
    }

    // Read from HttpContext.Items rather than the request header: CorrelationIdMiddleware
    // generates an ID when the client sends none, and only the Items value has it.
    public string? GetCorrelationId()
    {
        return _httpContextAccessor.HttpContext?.GetCorrelationId();
    }
}