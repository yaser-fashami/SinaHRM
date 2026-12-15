namespace SinaHRM.WebUI.Authentication;

/// <summary>
/// Configuration for the Keycloak OpenID Connect client used by the WebUI.
/// Keep ClientSecret server-side; never expose this options object to a browser.
/// </summary>
public sealed class KeycloakOptions
{
    public const string SectionName = "Keycloak";

    public string AuthServerUrl { get; set; } = string.Empty;

    public string Realm { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public string RedirectUri { get; set; } = string.Empty;

    // Optional endpoint overrides. When omitted, the OIDC discovery document is authoritative.
    public string? AuthorizationEndpoint { get; set; }

    public string? TokenEndpoint { get; set; }

    public string? UserInfoEndpoint { get; set; }

    public string? LogoutEndpoint { get; set; }

    /// <summary>
    /// The issuer base used by the OIDC middleware for discovery and token validation.
    /// </summary>
    public string Authority
    {
        get
        {
            var serverUrl = AuthServerUrl.TrimEnd('/');
            var realm = Realm.Trim('/');

            return string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(realm)
                ? string.Empty
                : $"{serverUrl}/realms/{realm}";
        }
    }
}
