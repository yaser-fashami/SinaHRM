using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using SinaHRM.WebUI.Authentication;
using Xunit;

namespace SinaHRM.Tests.Authentication;

public sealed class LogoutIntegrationTests
{
    [Fact]
    public async Task PostLogout_KeycloakWithoutIdToken_ClearsLocalTicketAndRedirectsToProvider()
    {
        using var testConfiguration = new TestEnvironmentVariables(new Dictionary<string, string?>
        {
            ["Keycloak__AuthServerUrl"] = "https://idp.test",
            ["Keycloak__Realm"] = "test",
            ["Keycloak__ClientId"] = "sinahrm-test",
            ["Keycloak__ClientSecret"] = "test-secret",
            ["Keycloak__RedirectUri"] = "https://app.test/signin-oidc",
            ["ApiSettings__BaseUrl"] = "https://api.test/"
        });

        await using var factory = new LogoutWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var signInResponse = await client.GetAsync("/__test/sign-in");
        Assert.Equal(System.Net.HttpStatusCode.NoContent, signInResponse.StatusCode);

        var authenticatedResponse = await client.GetStringAsync("/__test/auth-state");
        Assert.Equal("authenticated", authenticatedResponse);

        var logoutResponse = await client.PostAsync("/Logout", content: null);

        Assert.Equal(System.Net.HttpStatusCode.Redirect, logoutResponse.StatusCode);
        Assert.NotNull(logoutResponse.Headers.Location);
        Assert.Equal(
            "https://idp.test/realms/test/protocol/openid-connect/logout",
            logoutResponse.Headers.Location!.GetLeftPart(UriPartial.Path));

        var logoutQuery = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
            logoutResponse.Headers.Location.Query);

        Assert.True(logoutQuery.ContainsKey("post_logout_redirect_uri"));
        Assert.False(logoutQuery.ContainsKey("id_token_hint"));

        var setCookieHeaders = logoutResponse.Headers.GetValues("Set-Cookie");
        Assert.Contains(
            setCookieHeaders,
            header => header.Contains("__Host-SinaHRM.Auth=", StringComparison.Ordinal) &&
                      (header.Contains("expires=", StringComparison.OrdinalIgnoreCase) ||
                       header.Contains("max-age=0", StringComparison.OrdinalIgnoreCase)));

        var anonymousResponse = await client.GetStringAsync("/__test/auth-state");
        Assert.Equal("anonymous", anonymousResponse);

        Assert.NotEmpty(factory.TicketStore.RemovedKeys);
    }


    private sealed class TestEnvironmentVariables : IDisposable
    {
        private readonly Dictionary<string, string?> _originalValues = new();

        public TestEnvironmentVariables(IReadOnlyDictionary<string, string?> values)
        {
            foreach (var (key, value) in values)
            {
                _originalValues[key] = Environment.GetEnvironmentVariable(key);
                Environment.SetEnvironmentVariable(key, value);
            }
        }

        public void Dispose()
        {
            foreach (var (key, value) in _originalValues)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    private sealed class LogoutWebApplicationFactory : WebApplicationFactory<global::WebUiProgram>
    {
        private readonly OpenIdConnectConfiguration _oidcConfiguration = new()
        {
            Issuer = "https://idp.test/realms/test",
            EndSessionEndpoint = "https://idp.test/realms/test/protocol/openid-connect/logout"
        };

        public TrackingTicketStore TicketStore { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITicketStore>();
                services.AddSingleton(TicketStore);
                services.AddSingleton<ITicketStore>(provider =>
                    provider.GetRequiredService<TrackingTicketStore>());

                services.Configure<RazorPagesOptions>(options =>
                {
                    options.Conventions.ConfigureFilter(new IgnoreAntiforgeryTokenAttribute());
                });

                services.PostConfigure<OpenIdConnectOptions>(
                    OpenIdConnectDefaults.AuthenticationScheme,
                    options =>
                    {
                        options.ConfigurationManager =
                            new StaticConfigurationManager<OpenIdConnectConfiguration>(
                                _oidcConfiguration);
                    });

                services.AddTransient<IStartupFilter, TestAuthenticationEndpointsStartupFilter>();
            });
        }
    }

    private sealed class TestAuthenticationEndpointsStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    if (context.Request.Path == "/__test/sign-in")
                    {
                        var principal = new ClaimsPrincipal(
                            new ClaimsIdentity(
                                [
                                    new Claim(ClaimTypes.NameIdentifier, "integration-test-user"),
                                    new Claim("sina_auth_method", "keycloak")
                                ],
                                CookieAuthenticationDefaults.AuthenticationScheme));

                        await context.SignInAsync(
                            CookieAuthenticationDefaults.AuthenticationScheme,
                            principal,
                            new AuthenticationProperties
                            {
                                ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(10)
                            });

                        context.Response.StatusCode = StatusCodes.Status204NoContent;
                        return;
                    }

                    if (context.Request.Path == "/__test/auth-state")
                    {
                        var authentication = await context.AuthenticateAsync(
                            CookieAuthenticationDefaults.AuthenticationScheme);

                        context.Response.StatusCode = StatusCodes.Status200OK;
                        await context.Response.WriteAsync(
                            authentication.Succeeded ? "authenticated" : "anonymous");
                        return;
                    }

                    await nextMiddleware();
                });

                next(app);
            };
    }

    private sealed class TrackingTicketStore : ITicketStore
    {
        private readonly ConcurrentDictionary<string, AuthenticationTicket> _tickets = new();
        private readonly ConcurrentBag<string> _removedKeys = [];

        public IReadOnlyCollection<string> RemovedKeys => _removedKeys.ToArray();

        public Task<string> StoreAsync(AuthenticationTicket ticket)
        {
            var key = Guid.NewGuid().ToString("N");
            _tickets[key] = ticket;
            return Task.FromResult(key);
        }

        public Task RenewAsync(string key, AuthenticationTicket ticket)
        {
            _tickets[key] = ticket;
            return Task.CompletedTask;
        }

        public Task<AuthenticationTicket?> RetrieveAsync(string key)
        {
            _tickets.TryGetValue(key, out var ticket);
            return Task.FromResult(ticket);
        }

        public Task RemoveAsync(string key)
        {
            _tickets.TryRemove(key, out _);
            _removedKeys.Add(key);
            return Task.CompletedTask;
        }
    }
}
