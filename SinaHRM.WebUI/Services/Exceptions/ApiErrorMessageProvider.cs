using System.Net;

namespace SinaHRM.WebUI.Services.Exceptions;

public static class ApiErrorMessageProvider
{
    public static string GetMessage(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized =>
                "نشست کاربری شما معتبر نیست یا پایان یافته است. لطفاً دوباره وارد سامانه شوید.",
            HttpStatusCode.Forbidden =>
                "شما مجوز دسترسی به این بخش را ندارید.",
            HttpStatusCode.NotFound =>
                "اطلاعات یا منبع مورد درخواست پیدا نشد.",
            HttpStatusCode.BadRequest =>
                "درخواست ارسال‌شده معتبر نیست. لطفاً اطلاعات را بررسی کنید.",
            HttpStatusCode.Conflict =>
                "این عملیات با وضعیت فعلی اطلاعات سازگار نیست.",
            HttpStatusCode.UnprocessableEntity =>
                "اطلاعات ارسال‌شده قابل پردازش نیست.",
            HttpStatusCode.InternalServerError =>
                "در سمت سرور خطایی رخ داده است. لطفاً بعداً تلاش کنید.",
            HttpStatusCode.BadGateway =>
                "ارتباط با سرویس مقصد با مشکل مواجه شده است.",
            HttpStatusCode.ServiceUnavailable =>
                "سرویس مورد نظر موقتاً در دسترس نیست.",
            HttpStatusCode.GatewayTimeout =>
                "مهلت انتظار برای دریافت پاسخ سرویس به پایان رسید.",
            _ => "در انجام درخواست خطایی رخ داد. لطفاً بعداً تلاش کنید."
        };

    public static string GetNetworkErrorMessage() =>
        "ارتباط با سرویس برقرار نشد. لطفاً اتصال شبکه را بررسی و دوباره تلاش کنید.";
}
