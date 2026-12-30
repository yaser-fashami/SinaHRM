using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SinaHRM.WebUI.Pages;

public sealed class ChangePasswordModel(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : PageModel
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [BindProperty]
    public ChangePasswordInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? ErrorMessage { get; private set; }

    public IReadOnlyList<string> ErrorDetails { get; private set; } = Array.Empty<string>();

    public IActionResult OnGet()
    {
        if (!IsPasswordChangeRequired())
        {
            return RedirectToPage("/Index");
        }

        Input.UserName = User.Identity?.Name ?? string.Empty;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!IsPasswordChangeRequired())
        {
            return RedirectToPage("/Index");
        }

        if (!ModelState.IsValid ||
            string.IsNullOrWhiteSpace(Input.CurrentPassword) ||
            string.IsNullOrWhiteSpace(Input.NewPassword) ||
            string.IsNullOrWhiteSpace(Input.ConfirmNewPassword) ||
            string.IsNullOrWhiteSpace(Input.UserName))
        {
            ErrorMessage = "تمام فیلدها را تکمیل کنید.";
            return Page();
        }

        if (!string.Equals(Input.NewPassword, Input.ConfirmNewPassword, StringComparison.Ordinal))
        {
            ErrorMessage = "تکرار رمز عبور جدید مطابقت ندارد.";
            return Page();
        }

        var baseUrl = configuration["ApiSettings:BaseUrl"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var apiBaseUri))
        {
            ErrorMessage = "در حال حاضر امکان تغییر اطلاعات ورود وجود ندارد.";
            return Page();
        }

        var accessToken = await HttpContext.GetTokenAsync("access_token");
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            ErrorMessage = "نشست ورود معتبر نیست؛ دوباره وارد شوید.";
            return Page();
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(apiBaseUri, "api/v1/auth/local/change-password"))
        {
            Content = JsonContent.Create(new
            {
                currentPassword = Input.CurrentPassword,
                newPassword = Input.NewPassword,
                userName = Input.UserName.Trim()
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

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

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(
                    JsonOptions,
                    cancellationToken);
                if (string.IsNullOrWhiteSpace(problem?.Detail))
                {
                    ErrorMessage = "تغییر رمز عبور یا نام کاربری انجام نشد. اطلاعات واردشده را بررسی کنید.";
                }
                else
                {
                    ErrorDetails = problem.Detail.Split(
                        new[] { "\r\n", "\n" },
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                    if (ErrorDetails.Count == 0)
                    {
                        ErrorMessage = "تغییر اطلاعات ورود انجام نشد. لطفاً دوباره تلاش کنید.";
                    }
                }

                return Page();
            }

            var account = await response.Content.ReadFromJsonAsync<ChangedAccountResponse>(
                JsonOptions,
                cancellationToken);
            if (account is null ||
                string.IsNullOrWhiteSpace(account.UserName) ||
                account.MustChangePassword)
            {
                ErrorMessage = "پاسخ سرویس تغییر اطلاعات ورود معتبر نیست.";
                return Page();
            }

            var authentication = await HttpContext.AuthenticateAsync(
                CookieAuthenticationDefaults.AuthenticationScheme);
            if (!authentication.Succeeded || authentication.Properties is null)
            {
                ErrorMessage = "نشست ورود معتبر نیست؛ دوباره وارد شوید.";
                return Page();
            }

            var identity = new ClaimsIdentity(User.Identity);
            foreach (var claim in identity.FindAll(ClaimTypes.Name).ToArray())
            {
                identity.RemoveClaim(claim);
            }

            foreach (var claim in identity.FindAll("sina_must_change_password").ToArray())
            {
                identity.RemoveClaim(claim);
            }

            identity.AddClaim(new Claim(ClaimTypes.Name, account.UserName));
            identity.AddClaim(new Claim("sina_must_change_password", "false"));

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                authentication.Properties);
        }

        if (!string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl))
        {
            return LocalRedirect(ReturnUrl);
        }

        return RedirectToPage("/Index");
    }

    private bool IsPasswordChangeRequired() =>
        string.Equals(
            User.FindFirst("sina_must_change_password")?.Value,
            "true",
            StringComparison.OrdinalIgnoreCase);

    public sealed class ChangePasswordInput
    {
        public string CurrentPassword { get; set; } = string.Empty;
        public string NewPassword { get; set; } = string.Empty;
        public string ConfirmNewPassword { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
    }

    private sealed record ChangedAccountResponse(string? UserName, bool MustChangePassword);
}
