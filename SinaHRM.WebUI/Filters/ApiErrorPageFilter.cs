using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using SinaHRM.WebUI.Services.Exceptions;

namespace SinaHRM.WebUI.Filters;

public sealed class ApiErrorPageFilter(
    ILogger<ApiErrorPageFilter> logger,
    ITempDataDictionaryFactory tempDataFactory) : IAsyncPageFilter
{
    public const string ErrorMessageItemKey = "SinaHRM.GlobalErrorMessage";
    private const string AccessDeniedItemKey = "SinaHRM.GlobalErrorIsAccessDenied";

    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) =>
        Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext context,
        PageHandlerExecutionDelegate next)
    {
        var executedContext = await next();
        var exception = executedContext.Exception;

        if (exception is null || executedContext.ExceptionHandled)
            return;

        string message;

        if (exception is ApiException apiException)
        {
            message = ApiErrorMessageProvider.GetMessage(apiException.StatusCode);

            logger.LogWarning(
                exception,
                "API request failed. StatusCode: {StatusCode}, TraceId: {TraceId}",
                (int)apiException.StatusCode,
                apiException.TraceId);
        }
        else if (exception is HttpRequestException)
        {
            message = ApiErrorMessageProvider.GetNetworkErrorMessage();

            logger.LogError(exception, "Unable to communicate with SinaHRM API.");
        }
        else
        {
            return;
        }

        var tempData = tempDataFactory.GetTempData(context.HttpContext);
        tempData[ErrorMessageItemKey] = message;
        tempData[AccessDeniedItemKey] =
            exception is ApiException { StatusCode: System.Net.HttpStatusCode.Forbidden };

        executedContext.ExceptionHandled = true;
        executedContext.Result = new RedirectToPageResult("/Error");
    }
}
