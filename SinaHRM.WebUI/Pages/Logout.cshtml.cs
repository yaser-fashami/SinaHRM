using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SinaHRM.WebUI.Pages;

public sealed class LogoutModel : PageModel
{
    public async Task<IActionResult> OnPostAsync()
    {
        var authenticationMethod =
            User.FindFirst("sina_auth_method")?.Value;

        // Support sessions created before the authentication-method claim was added.
        var idToken = await HttpContext.GetTokenAsync("id_token");

        var isKeycloakLogin = authenticationMethod switch
        {
            "keycloak" => true,
            "local" => false,
            _ => !string.IsNullOrWhiteSpace(idToken)
        };

        if (isKeycloakLogin)
        {
            var properties = new AuthenticationProperties
            {
                RedirectUri = Url.Content("~/Login?loggedOut=true")
            };

            // Preserve the ID token for the OIDC handler before it clears the local cookie.
            if (!string.IsNullOrWhiteSpace(idToken))
            {
                properties.StoreTokens(
                [
                    new AuthenticationToken
                    {
                        Name = "id_token",
                        Value = idToken
                    }
                ]);
            }

            // OIDC middleware reads the ID token, signs out the configured cookie scheme,
            // then redirects the browser to the provider's end-session endpoint.
            // Run OIDC first so it can read id_token from the current cookie ticket,
            // then explicitly sign out the cookie scheme to remove the server-side ticket.
            return SignOut(
                properties,
                OpenIdConnectDefaults.AuthenticationScheme,
                CookieAuthenticationDefaults.AuthenticationScheme);
        }

        await HttpContext.SignOutAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);

        return RedirectToPage("/Login", new { loggedOut = true });
    }
}
