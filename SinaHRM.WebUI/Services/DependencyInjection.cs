using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Distributed;
using SinaHRM.WebUI.Authentication;
using SinaHRM.WebUI.Filters;
using SinaHRM.WebUI.Services.ContractManagement;
using SinaHRM.WebUI.Services.Exceptions;
using SinaHRM.WebUI.Services.Identity;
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
        services.AddTransient<ApiErrorHandler>();
        services.AddScoped<ApiErrorPageFilter>();

        services.AddHttpClient("SinaHRM.Api", client =>
        {
            client.BaseAddress = baseUri;
        });

        services.AddHttpClient<IContractManagementApiClient, ContractApiClient>(client =>
        {
            client.BaseAddress = baseUri;
        })
        .AddHttpMessageHandler<KeycloakTokenHandler>()
        .AddHttpMessageHandler<ApiErrorHandler>();

        services.AddHttpClient<IUserProfileApiClient, UserProfileApiClient>(client =>
        {
            client.BaseAddress = baseUri;
        })
        .AddHttpMessageHandler<KeycloakTokenHandler>();

        return services;
    }

    public static IServiceCollection AddServerSideCookieTicketStore(this IServiceCollection services)
    {
        services.AddDistributedMemoryCache();
        services.AddSingleton<ITicketStore, DistributedCacheTicketStore>();
        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<ITicketStore>((options, ticketStore) =>
            {
                options.SessionStore = ticketStore;
            });

        return services;
    }
}

/// <summary>
/// Stores authentication tickets, including saved access tokens, outside the browser cookie.
/// The browser receives only the opaque ticket key.
/// </summary>
public sealed class DistributedCacheTicketStore(IDistributedCache cache) : ITicketStore
{
    private const string KeyPrefix = "SinaHRM:AuthTicket:";

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var key = Guid.NewGuid().ToString("N");
        await SaveAsync(key, ticket);
        return key;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(ticket);

        return SaveAsync(key, ticket);
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var data = await cache.GetAsync(KeyPrefix + key);
        return data is null ? null : TicketSerializer.Default.Deserialize(data);
    }

    public Task RemoveAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return cache.RemoveAsync(KeyPrefix + key);
    }

    private Task SaveAsync(string key, AuthenticationTicket ticket)
    {
        var expiresAt = ticket.Properties.ExpiresUtc ?? DateTimeOffset.UtcNow.AddDays(14);
        var options = new DistributedCacheEntryOptions
        {
            AbsoluteExpiration = expiresAt
        };

        return cache.SetAsync(
            KeyPrefix + key,
            TicketSerializer.Default.Serialize(ticket),
            options);
    }
}
