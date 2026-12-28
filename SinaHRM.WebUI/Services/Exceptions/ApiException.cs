using System.Net;

namespace SinaHRM.WebUI.Services.Exceptions;

public sealed class ApiException(
    HttpStatusCode statusCode,
    string? traceId = null) : Exception($"The API returned HTTP {(int)statusCode} ({statusCode}).")
{
    public HttpStatusCode StatusCode { get; } = statusCode;
    public string? TraceId { get; } = traceId;
}
