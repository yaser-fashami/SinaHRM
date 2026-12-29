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

            return SignOut(
                properties,
                CookieAuthenticationDefaults.AuthenticationScheme,
                OpenIdConnectDefaults.AuthenticationScheme);
        }

        await HttpContext.SignOutAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);

        return RedirectToPage("/Login", new { loggedOut = true });
    }
}
