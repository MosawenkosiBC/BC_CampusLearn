using System.Security.Claims;
using BC_CampusLearn.Authentication;
using BC_CampusLearn.Authentication.Development;
using BC_CampusLearn.Pages.Account;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Xunit;

namespace BC_CampusLearn.Tests;

public class SignInRedirectTests
{
    [Theory]
    [InlineData("admin", "Admin", "/Tutors/TutorDashboard")]
    [InlineData("superadmin", "SuperAdmin", "/Tutors/TutorDashboard")]
    [InlineData("counsellor", "Counsellor", "/Tutors/TutorDashboard")]
    [InlineData("tutor-head", "HeadOfTutors", "/Administrator/Admin/Dashboard")]
    [InlineData("admin", "Admin", "/Account/AccessDenied?ReturnUrl=%2FTutors%2FTutorDashboard")]
    public async Task DevelopmentAccountSwitchAlwaysUsesSavedRoleLandingPage(string account, string role, string previousUrl)
    {
        var authentication = new Authentication();
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(authentication).BuildServiceProvider();
        SignInModel page = CreatePage(services, development: true);
        page.DevelopmentAccount = account;
        page.ReturnUrl = previousUrl;

        var result = Assert.IsType<LocalRedirectResult>(await page.OnPostAsync());

        Assert.Equal("/Account/PostLogin", result.Url);
        Assert.Equal(role, authentication.SignedInPrincipal?.FindFirstValue(EntraClaimTypes.DevelopmentRole));
    }

    [Fact]
    public async Task MicrosoftSignInPreservesLocalReturnUrl()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        SignInModel page = CreatePage(services, development: false);
        page.ReturnUrl = "/Administrator/Tutors";

        var challenge = Assert.IsType<ChallengeResult>(await page.OnPostAsync());

        Assert.Equal(page.ReturnUrl, challenge.Properties?.RedirectUri);
    }

    private static SignInModel CreatePage(IServiceProvider services, bool development)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:UseDevelopmentAuthentication"] = "true"
        }).Build();
        var page = new SignInModel(new Environment { EnvironmentName = development ? "Development" : "Production" },
            configuration, Account<DevelopmentUserOptions>(), Account<DevelopmentStudentOptions>(),
            Account<DevelopmentAdminOptions>(), Account<DevelopmentTutorHeadOptions>(),
            Account<DevelopmentSuperAdminOptions>(), Account<DevelopmentCounsellorOptions>());
        page.PageContext = new PageContext { HttpContext = new DefaultHttpContext { RequestServices = services } };
        page.Url = new Urls();
        return page;
    }

    private static IOptions<T> Account<T>() where T : DevelopmentUserOptions, new() => Options.Create(new T
    {
        TenantId = "11111111-1111-1111-1111-111111111111", ObjectId = "22222222-2222-2222-2222-222222222222",
        PersonnelNumber = "STAFF1", DisplayName = "Staff", Email = "staff@example.com"
    });

    private sealed class Urls : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        public string? Action(UrlActionContext context) => null;
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => new UrlHelper(ActionContext).IsLocalUrl(url);
        public string? Link(string? routeName, object? values) => null;
        public string? RouteUrl(UrlRouteContext context) => "/Account/PostLogin";
    }

    private sealed class Authentication : IAuthenticationService
    {
        public ClaimsPrincipal? SignedInPrincipal { get; private set; }
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            SignedInPrincipal = principal;
            return Task.CompletedTask;
        }
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private sealed class Environment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
