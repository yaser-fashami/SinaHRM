using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using SinaHRM.WebUI.Authentication;
using SinaHRM.WebUI.Filters;
using SinaHRM.WebUI.Services;

var builder = WebApplication.CreateBuilder(args);

var keycloak = builder.Configuration
    .GetSection(KeycloakOptions.SectionName)
    .Get<KeycloakOptions>() ?? new KeycloakOptions();

if (string.IsNullOrWhiteSpace(keycloak.Authority) ||
    string.IsNullOrWhiteSpace(keycloak.ClientId) ||
    string.IsNullOrWhiteSpace(keycloak.ClientSecret) ||
    !Uri.TryCreate(keycloak.RedirectUri, UriKind.Absolute, out var redirectUri))
{
    throw new InvalidOperationException(
        "Keycloak configuration is incomplete. Configure AuthServerUrl, Realm, ClientId, ClientSecret and an absolute RedirectUri.");
}

if (!builder.Environment.IsDevelopment() &&
    !string.Equals(redirectUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException("Keycloak:RedirectUri must use HTTPS outside Development.");
}

if (!string.IsNullOrWhiteSpace(keycloak.LogoutEndpoint))
{
    if (!Uri.TryCreate(keycloak.LogoutEndpoint, UriKind.Absolute, out var logoutUri))
    {
        throw new InvalidOperationException(
            "Keycloak:LogoutEndpoint must be an absolute URL.");
    }

    if (!builder.Environment.IsDevelopment() &&
        !string.Equals(logoutUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            "Keycloak:LogoutEndpoint must use HTTPS outside Development.");
    }
}

builder.Services.Configure<KeycloakOptions>(
    builder.Configuration.GetSection(KeycloakOptions.SectionName));

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/Error");
})
.AddMvcOptions(options =>
{
    options.Filters.AddService<ApiErrorPageFilter>();
    options.Filters.AddService<MustChangePasswordPageFilter>();
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<MustChangePasswordPageFilter>();
builder.Services.AddApiServices(builder.Configuration);
builder.Services.AddServerSideCookieTicketStore();

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
    {
        options.Cookie.Name = "__Host-SinaHRM.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.LoginPath = "/Login";
        options.AccessDeniedPath = "/Error";
        options.SlidingExpiration = true;
        options.Events.OnRedirectToAccessDenied = context =>
        {
            var redirectUri = $"{context.Request.PathBase}{options.AccessDeniedPath}?accessDenied=true";
            context.Response.Redirect(redirectUri);
            return Task.CompletedTask;
        };
    })
    .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
    {
        options.Authority = keycloak.Authority;
        options.ClientId = keycloak.ClientId;
        options.ClientSecret = keycloak.ClientSecret;
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.UsePkce = true;
        options.SaveTokens = true;
        options.GetClaimsFromUserInfoEndpoint = true;
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.CallbackPath = redirectUri.AbsolutePath;
        options.SignOutScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Scope.Add("email");
        options.TokenValidationParameters.NameClaimType = "preferred_username";
        options.Events.OnRedirectToIdentityProvider = context =>
        {
            context.ProtocolMessage.RedirectUri = keycloak.RedirectUri;
            return Task.CompletedTask;
        };
        options.Events.OnTokenValidated = context =>
        {
            if (context.Principal?.Identity is ClaimsIdentity identity &&
                !identity.HasClaim(claim => claim.Type == "sina_auth_method"))
            {
                identity.AddClaim(new Claim("sina_auth_method", "keycloak"));
            }

            return Task.CompletedTask;
        };
        options.Events.OnRedirectToIdentityProviderForSignOut = context =>
        {
            if (!string.IsNullOrWhiteSpace(keycloak.LogoutEndpoint))
            {
                context.ProtocolMessage.IssuerAddress = keycloak.LogoutEndpoint;
            }

            return Task.CompletedTask;
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();

// Expose a uniquely named type from this assembly to avoid the global Program
// type collision with the WebAPI project in the test assembly.
public sealed class WebUiProgram { }
