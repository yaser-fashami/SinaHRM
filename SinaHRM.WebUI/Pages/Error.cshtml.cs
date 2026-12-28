using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Diagnostics;

namespace SinaHRM.WebUI.Pages;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public class ErrorModel : PageModel
{
    private const string GlobalErrorMessageKey = "SinaHRM.GlobalErrorMessage";
    private const string GlobalErrorIsAccessDeniedKey = "SinaHRM.GlobalErrorIsAccessDenied";

    public string? RequestId { get; private set; }

    public string Title { get; private set; } = "خطای سیستم";

    public string Message { get; private set; } =
        "در پردازش درخواست شما خطایی رخ داده است. لطفاً بعداً تلاش کنید.";

    public bool IsAccessDenied { get; private set; }

    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);

    public void OnGet()
    {
        RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;

        if (TempData.TryGetValue(GlobalErrorMessageKey, out var errorMessage) &&
            errorMessage is string message)
        {
            Title = "خطای درخواست";
            Message = message;

            IsAccessDenied =
                TempData.TryGetValue(GlobalErrorIsAccessDeniedKey, out var isAccessDenied) &&
                isAccessDenied is bool accessDenied &&
                accessDenied;

            if (IsAccessDenied)
                Title = "عدم دسترسی";

            return;
        }

        if (string.Equals(
            Request.Query["accessDenied"],
            "true",
            StringComparison.OrdinalIgnoreCase))
        {
            Title = "عدم دسترسی";
            Message = "شما مجوز دسترسی به این بخش را ندارید.";
            IsAccessDenied = true;
        }
    }
}
