using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SinaHRM.WebUI.Pages;

public sealed class LoginModel(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : PageModel
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [BindProperty]
    public LocalLoginInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? ErrorMessage { get; private set; }

    public async Task<IActionResult> OnPostLocalAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid ||
            string.IsNullOrWhiteSpace(Input.UserName) ||
            string.IsNullOrEmpty(Input.Password))
        {
            ErrorMessage = "نام کاربری و رمز عبور را وارد کنید.";
            return Page();
        }

        var baseUrl = configuration["ApiSettings:BaseUrl"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var apiBaseUri))
        {
            ErrorMessage = "در حال حاضر امکان ورود وجود ندارد.";
            return Page();
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(apiBaseUri, "api/v1/auth/local/login"))
        {
            Content = JsonContent.Create(new
            {
                userName = Input.UserName.Trim(),
                password = Input.Password
            })
        };

        HttpResponseMessage response;
        try
        {
            response = await httpClientFactory.CreateClient("SinaHRM.Api")
                .SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException)
        {
            ErrorMessage = "ارتباط با سرویس احراز هویت برقرار نشد.";
            return Page();
        }

        var mustChangePassword = false;

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                ErrorMessage = "نام کاربری یا رمز عبور معتبر نیست.";
                return Page();
            }

            var authentication = await response.Content
                .ReadFromJsonAsync<LocalAuthenticationResponse>(JsonOptions, cancellationToken);

            if (authentication is null ||
                string.IsNullOrWhiteSpace(authentication.AccessToken) ||
                authentication.UserId == Guid.Empty ||
                authentication.ExpiresAtUtc <= DateTime.UtcNow)
            {
                ErrorMessage = "پاسخ سرویس احراز هویت معتبر نیست.";
                return Page();
            }

            mustChangePassword = authentication.MustChangePassword;

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, authentication.UserId.ToString()),
                new Claim(ClaimTypes.Name, authentication.UserName),
                new Claim("sina_user_id", authentication.UserId.ToString()),
                new Claim("sina_auth_method", "local"),
                new Claim("sina_must_change_password", authentication.MustChangePassword ? "true" : "false")
            };

            var identity = new ClaimsIdentity(
                claims,
                CookieAuthenticationDefaults.AuthenticationScheme,
                ClaimTypes.Name,
                ClaimTypes.Role);

            var expiresAt = new DateTimeOffset(
                DateTime.SpecifyKind(authentication.ExpiresAtUtc, DateTimeKind.Utc));

            var properties = new AuthenticationProperties
            {
                IsPersistent = false,
                AllowRefresh = true,
                IssuedUtc = DateTimeOffset.UtcNow,
                ExpiresUtc = expiresAt
            };

            properties.StoreTokens(
            [
                new AuthenticationToken
                {
                    Name = "access_token",
                    Value = authentication.AccessToken
                },
                new AuthenticationToken
                {
                    Name = "token_type",
                    Value = authentication.TokenType
                },
                new AuthenticationToken
                {
                    Name = "expires_at",
                    Value = expiresAt.ToString("O")
                }
            ]);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                properties);
        }

        if (mustChangePassword)
        {
            return RedirectToPage("/ChangePassword", new { returnUrl = ReturnUrl });
        }

        if (!string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl))
        {
            return LocalRedirect(ReturnUrl);
        }

        return RedirectToPage("/Index");
    }

    public IActionResult OnGetOrganization()
    {
        var properties = new AuthenticationProperties
        {
            RedirectUri = Url.Content("~/")
        };

        return Challenge(properties, OpenIdConnectDefaults.AuthenticationScheme);
    }

    public sealed class LocalLoginInput
    {
        public string UserName { get; set; } = string.Empty;

        public string Password { get; set; } = string.Empty;
    }

    private sealed record LocalAuthenticationResponse(
        string AccessToken,
        DateTime ExpiresAtUtc,
        Guid UserId,
        string UserName,
        bool MustChangePassword,
        string TokenType = "Bearer");
}
