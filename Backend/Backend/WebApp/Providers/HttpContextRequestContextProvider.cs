using App.Application.Interfaces;
using Microsoft.AspNetCore.Http;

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
}