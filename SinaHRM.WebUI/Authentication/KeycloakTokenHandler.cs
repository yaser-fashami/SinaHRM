using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace SinaHRM.WebUI.Authentication;

/// <summary>
/// Forwards the current WebUI user's Keycloak access token to the configured SinaHRM API.
/// The token is read from the server-side authentication ticket and is never sent to the browser.
/// </summary>
public sealed class KeycloakTokenHandler(
    IHttpContextAccessor httpContextAccessor,
    IConfiguration configuration) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var httpContext = httpContextAccessor.HttpContext;

        if (httpContext?.User.Identity?.IsAuthenticated != true ||
            !TargetsConfiguredApi(request, configuration["ApiSettings:BaseUrl"]))
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var accessToken = await httpContext.GetTokenAsync("access_token");

        if (!string.IsNullOrWhiteSpace(accessToken) &&
            request.Headers.Authorization is null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                accessToken);
        }

        return await base.SendAsync(request, cancellationToken);
    }

    private static bool TargetsConfiguredApi(HttpRequestMessage request, string? configuredBaseUrl)
    {
        if (!Uri.TryCreate(configuredBaseUrl, UriKind.Absolute, out var apiBaseUri) ||
            request.RequestUri is not { IsAbsoluteUri: true } requestUri)
        {
            return false;
        }

        return Uri.Compare(
            apiBaseUri,
            requestUri,
            UriComponents.SchemeAndServer,
            UriFormat.SafeUnescaped,
            StringComparison.OrdinalIgnoreCase) == 0;
    }
}
