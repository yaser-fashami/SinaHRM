using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SinaHRM.WebUI.Pages.ContractManagement
{
    public class contract_viewerModel(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration) : PageModel
    {
        public void OnGet()
        {
        }

        public async Task<IActionResult> OnGetContentAsync(
            int id,
            CancellationToken cancellationToken)
        {
            if (id <= 0)
            {
                return BadRequest("شناسه قرارداد معتبر نیست.");
            }

            var accessToken = await HttpContext.GetTokenAsync("access_token");
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                return Unauthorized();
            }

            var apiBaseUrl = configuration["ApiSettings:BaseUrl"];
            if (!Uri.TryCreate(apiBaseUrl, UriKind.Absolute, out var apiBaseUri))
            {
                return StatusCode(StatusCodes.Status500InternalServerError);
            }

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri(apiBaseUri,
                    $"api/v1.0/ContractManagement/contract-viewer?id={id}"));

            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(
                new MediaTypeWithQualityHeaderValue("text/html"));

            try
            {
                using var response = await httpClientFactory
                    .CreateClient("SinaHRM.Api")
                    .SendAsync(request, cancellationToken);

                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                var contentType = response.Content.Headers.ContentType?.ToString()
                    ?? "text/html; charset=utf-8";

                return new ContentResult
                {
                    Content = content,
                    ContentType = contentType,
                    StatusCode = (int)response.StatusCode
                };
            }
            catch (HttpRequestException)
            {
                return StatusCode(
                    StatusCodes.Status502BadGateway,
                    "ارتباط با سرویس قراردادها برقرار نشد.");
            }
        }
    }
}
