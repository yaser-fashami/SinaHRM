using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SinaHRM.WebUI.Pages;

public sealed class LoginModel : PageModel
{
    public IActionResult OnGetOrganization()
    {
        var properties = new AuthenticationProperties
        {
            RedirectUri = Url.Content("~/")
        };

        return Challenge(properties, OpenIdConnectDefaults.AuthenticationScheme);
    }
}
