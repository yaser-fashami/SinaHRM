using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SinaHRM.WebUI.Pages.ContractManagement
{
    public class ContractTemplateModel(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration) : PageModel
    {
        public void OnGet()
        {
        }

        public async Task<IActionResult> OnGetGetHRContractTemplateAsync(
            string code,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(code))
                return BadRequest("کد قالب قرارداد معتبر نیست.");

            var accessToken = await HttpContext.GetTokenAsync("access_token");
            if (string.IsNullOrWhiteSpace(accessToken))
                return Unauthorized();

            if (!Uri.TryCreate(configuration["ApiSettings:BaseUrl"], UriKind.Absolute, out var apiBaseUri))
                return StatusCode(StatusCodes.Status500InternalServerError);

            var targetUri = new Uri(apiBaseUri,
                $"api/v1.0/contractManagement/GetHRContractTemplate?code={Uri.EscapeDataString(code)}");

            using var request = new HttpRequestMessage(HttpMethod.Get, targetUri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            return await SendApiRequestAsync(request, cancellationToken);
        }

        public async Task<IActionResult> OnPostSaveContractTemplateAsync(
            [FromBody] SaveContractTemplateRequest input,
            CancellationToken cancellationToken)
        {
            if (input is null || string.IsNullOrWhiteSpace(input.Code))
                return BadRequest("کد قالب قرارداد معتبر نیست.");

            var accessToken = await HttpContext.GetTokenAsync("access_token");
            if (string.IsNullOrWhiteSpace(accessToken))
                return Unauthorized();

            if (!Uri.TryCreate(configuration["ApiSettings:BaseUrl"], UriKind.Absolute, out var apiBaseUri))
                return StatusCode(StatusCodes.Status500InternalServerError);

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                new Uri(apiBaseUri, "api/v1.0/contractManagement/saveCT"))
            {
                Content = JsonContent.Create(new { text = input.Text, code = input.Code })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            return await SendApiRequestAsync(request, cancellationToken);
        }

        private async Task<IActionResult> SendApiRequestAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            try
            {
                using var response = await httpClientFactory.CreateClient("SinaHRM.Api")
                    .SendAsync(request, cancellationToken);
                var content = await response.Content.ReadAsStringAsync(cancellationToken);

                return new ContentResult
                {
                    Content = content,
                    ContentType = response.Content.Headers.ContentType?.ToString()
                        ?? "text/plain; charset=utf-8",
                    StatusCode = (int)response.StatusCode
                };
            }
            catch (HttpRequestException)
            {
                return StatusCode(StatusCodes.Status502BadGateway,
                    "ارتباط با سرویس قالب قرارداد برقرار نشد.");
            }
        }

        public sealed record SaveContractTemplateRequest(string Text, string Code);
    }
}