namespace App.Application.Interfaces;

// Provides HTTP request context information without depending on HTTP infrastructure.
public interface IRequestContextProvider
{
    // Gets the client's IP address.
    string? GetClientIpAddress();
    
    // Gets a request header value.
    string? GetHeaderValue(string headerName);

    // Gets the correlation ID assigned to the current request (client-supplied or generated).
    string? GetCorrelationId();
}