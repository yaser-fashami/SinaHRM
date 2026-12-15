using SinaHRM.WebUI.Authentication;
using SinaHRM.WebUI.Services.ContractManagement;
using SinaHRM.WebUI.Services.Interfaces;

namespace SinaHRM.WebUI.Services;

public static class DependencyInjection
{
    public static IServiceCollection AddApiServices(this IServiceCollection services, IConfiguration configuration)
    {
        var baseUrl = configuration["ApiSettings:BaseUrl"];

        if (!Uri.TryCreate(
                baseUrl,
                UriKind.Absolute,
                out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException(
                "ApiSettings:BaseUrl must be a valid absolute HTTP or HTTPS URL.");
        }

        services.AddTransient<KeycloakTokenHandler>();

        services.AddHttpClient<IContractManagementApiClient, ContractApiClient>(client =>
        {
            client.BaseAddress = baseUri;
        })
        .AddHttpMessageHandler<KeycloakTokenHandler>();

        return services;
    }
}
