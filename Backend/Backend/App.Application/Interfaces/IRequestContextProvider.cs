namespace App.Application.Interfaces;

// Provides HTTP request context information without depending on HTTP infrastructure.
public interface IRequestContextProvider
{
    // Gets the client's IP address.
    string? GetClientIpAddress();
    
    // Gets a request header value.
    string? GetHeaderValue(string headerName);
    
    // Gets a cookie value from the request.
    string? GetCookieValue(string cookieName);
    
    // Sets a response cookie with the specified options.
    void SetCookie(string name, string value, int expiryDays = 30, bool httpOnly = true);

    // Gets the current request path.
    string? GetRequestPath();
}