using System.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SinaHRM.WebUI.Pages
{
    [ResponseCache(
        Duration = 0,
        Location = ResponseCacheLocation.None,
        NoStore = true)]
    [IgnoreAntiforgeryToken]
    public class ErrorModel : PageModel
    {
        public string? RequestId { get; private set; }

        public string Title { get; private set; } = "خطا";

        public string Message { get; private set; } =
            "در پردازش درخواست شما خطایی رخ داده است. لطفاً بعداً تلاش کنید.";

        public bool IsAccessDenied { get; private set; }

        public bool ShowRequestId =>
            !string.IsNullOrWhiteSpace(RequestId);

        public void OnGet()
        {
            RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;

            if (TempData.TryGetValue(
                "SinaHRM.GlobalErrorMessage",
                out var errorMessage)
                && errorMessage is string message)
            {
                Title = "عدم دسترسی";
                Message = message;
                IsAccessDenied = true;
                return;
            }

            if (Request.Query["accessDenied"] == "true")
            {
                Title = "عدم دسترسی";
                Message = "شما مجوز دسترسی به این بخش را ندارید.";
                IsAccessDenied = true;
            }
        }
    }
}
