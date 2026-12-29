using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SinaHRM.WebUI.Pages;
using Xunit;

namespace SinaHRM.Tests.Authentication;

public sealed class LogoutModelTests
{
    [Fact]
    public async Task OnPostAsync_KeycloakSessionWithoutIdToken_StillReturnsOpenIdConnectSignOut()
    {
        var authenticationService = new FakeAuthenticationService();
        var services = new ServiceCollection()
            .AddSingleton<IAuthenticationService>(authenticationService)
            .AddSingleton<IUrlHelperFactory, FakeUrlHelperFactory>()
            .BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = services
        };

        httpContext.User = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim("sina_auth_method", "keycloak")],
                authenticationType: "test"));

        var pageContext = new PageContext(
            new ActionContext(
                httpContext,
                new RouteData(),
                new PageActionDescriptor()));

        var model = new LogoutModel
        {
            PageContext = pageContext
        };

        var result = await model.OnPostAsync();

        var signOutResult = Assert.IsType<SignOutResult>(result);
        Assert.Contains(
            OpenIdConnectDefaults.AuthenticationScheme,
            signOutResult.AuthenticationSchemes);
        Assert.Equal(
            "/Login?loggedOut=true",
            signOutResult.Properties?.RedirectUri);
        Assert.Empty(signOutResult.Properties?.GetTokens() ?? []);
        Assert.Null(authenticationService.LastSignOutScheme);
    }

    private sealed class FakeAuthenticationService : IAuthenticationService
    {
        private readonly AuthenticationTicket _ticket = new(
            new ClaimsPrincipal(new ClaimsIdentity()),
            new AuthenticationProperties(),
            "Test");

        public string? LastSignOutScheme { get; private set; }

        public Task<AuthenticateResult> AuthenticateAsync(
            HttpContext context,
            string? scheme)
        {
            return Task.FromResult(AuthenticateResult.Success(_ticket));
        }

        public Task ChallengeAsync(
            HttpContext context,
            string? scheme,
            AuthenticationProperties? properties) =>
            Task.CompletedTask;

        public Task ForbidAsync(
            HttpContext context,
            string? scheme,
            AuthenticationProperties? properties) =>
            Task.CompletedTask;

        public Task SignInAsync(
            HttpContext context,
            string? scheme,
            ClaimsPrincipal principal,
            AuthenticationProperties? properties) =>
            Task.CompletedTask;

        public Task SignOutAsync(
            HttpContext context,
            string? scheme,
            AuthenticationProperties? properties)
        {
            LastSignOutScheme = scheme;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeUrlHelperFactory : IUrlHelperFactory
    {
        private readonly IUrlHelper _urlHelper = new FakeUrlHelper();

        public IUrlHelper GetUrlHelper(ActionContext context) => _urlHelper;
    }

    private sealed class FakeUrlHelper : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new(
            new DefaultHttpContext(),
            new RouteData(),
            new ActionDescriptor());

        public string? Action(UrlActionContext actionContext) => null;

        public string? Content(string? contentPath)
        {
            if (string.IsNullOrEmpty(contentPath) ||
                !contentPath.StartsWith("~/", StringComparison.Ordinal))
            {
                return contentPath;
            }

            return "/" + contentPath[2..];
        }

        public bool IsLocalUrl(string? url) => false;

        public string? Link(string? routeName, object? values) => null;

        public string? RouteUrl(UrlRouteContext routeContext) => null;
    }
}
