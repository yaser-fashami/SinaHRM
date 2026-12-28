using System.Net;

namespace SinaHRM.WebUI.Services.Exceptions;

public sealed class ApiErrorHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);

        if (response.IsSuccessStatusCode)
            return response;

        var statusCode = response.StatusCode;

        var traceId = response.Headers.TryGetValues(
            "X-Correlation-ID",
            out var values)
                ? values.FirstOrDefault()
                : null;

        response.Dispose();

        throw new ApiException(statusCode, traceId);
    }
}
