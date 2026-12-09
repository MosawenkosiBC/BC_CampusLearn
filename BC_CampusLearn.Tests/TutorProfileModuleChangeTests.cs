using BC_CampusLearn.Authentication;
using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Models.ViewModels;
using BC_CampusLearn.Pages.Tutors;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BC_CampusLearn.Tests;

public class TutorProfileModuleChangeTests
{
    [Fact]
    public async Task RequestModuleChangeCreatesOneRequestForEachSelectedModule()
    {
        await using ApplicationDbContext context = await CreateContextAsync();
        ProfileModel page = SetupPage(context);
        page.ModuleRequestInput = new TutorModuleChangeRequestInput
        {
            RequestType = TutorModuleChangeRequestType.Add,
            ProgrammeModuleIds = [1, 2, 2],
            Reason = "I can confidently tutor both modules."
        };

        IActionResult result = await page.OnPostRequestModuleChangeAsync(default);

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("modules", redirect.RouteValues!["Tab"]);
        TutorModuleChangeRequest[] requests = await context.TutorModuleChangeRequests
            .OrderBy(request => request.ProgrammeModuleId)
            .ToArrayAsync();
        Assert.Equal([1, 2], requests.Select(request => request.ProgrammeModuleId));
        Assert.All(requests, request =>
        {
            Assert.Equal(TutorModuleChangeRequestType.Add, request.RequestType);
            Assert.Equal(TutorAccountRequestStatus.Pending, request.Status);
        });
    }

    [Fact]
    public async Task RequestModuleChangeEmailsActiveAdminsAndSuperAdmins()
    {
        await using ApplicationDbContext context = await CreateContextAsync();
        context.BcUsers.AddRange(
            new BcUser
            {
                BcUserId = 2, DisplayName = "Active Admin",
                Email = "admin@campus.test", Role = BcUserRole.Admin,
                IsAdministrativeAccessActive = true
            },
            new BcUser
            {
                BcUserId = 3, DisplayName = "Active Super Admin",
                Email = "superadmin@campus.test", Role = BcUserRole.SuperAdmin,
                IsAdministrativeAccessActive = true
            },
            new BcUser
            {
                BcUserId = 4, DisplayName = "Inactive Admin",
                Email = "inactive@campus.test", Role = BcUserRole.Admin,
                IsAdministrativeAccessActive = false
            },
            new BcUser
            {
                BcUserId = 5, DisplayName = "Tutor Head",
                Email = "head@campus.test", Role = BcUserRole.HeadOfTutors,
                IsAdministrativeAccessActive = true
            });
        await context.SaveChangesAsync();
        ProfileModel page = SetupPage(context);
        page.ModuleRequestInput = new TutorModuleChangeRequestInput
        {
            RequestType = TutorModuleChangeRequestType.Add,
            ProgrammeModuleIds = [1, 2],
            Reason = "I am qualified to tutor both modules."
        };

        await page.OnPostRequestModuleChangeAsync(CancellationToken.None);

        List<EmailNotificationOutbox> emails = await context
            .EmailNotificationOutbox
            .Where(email => email.Subject == "Module change request submitted")
            .OrderBy(email => email.RecipientEmail)
            .ToListAsync();
        Assert.Equal(
            ["admin@campus.test", "superadmin@campus.test"],
            emails.Select(email => email.RecipientEmail));
        Assert.All(emails, email =>
        {
            Assert.Contains("Test Tutor submitted a request to add 2 modules", email.Body);
            Assert.Contains("PRG101 - Programming", email.Body);
            Assert.Contains("DBS201 - Databases", email.Body);
            Assert.Equal("/Administrator/Modules?Tab=requests", email.ActionPath);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequestModuleChangeAllowsOtherProgrammesButRejectsUnknownModules(bool unknownModule)
    {
        await using ApplicationDbContext context = await CreateContextAsync();
        context.ProgrammesOfStudy.Add(new ProgrammeOfStudy { Id = 2, Name = "Business" });
        context.ProgrammeModules.Add(new ProgrammeModule
        {
            ProgrammeModuleId = 3,
            ProgrammeId = 2,
            ModuleCode = "BUS101",
            ModuleName = "Business",
            YearOfStudy = 1
        });
        await context.SaveChangesAsync();
        ProfileModel page = SetupPage(context);
        page.ModuleRequestInput = new TutorModuleChangeRequestInput
        {
            RequestType = TutorModuleChangeRequestType.Add,
            ProgrammeModuleIds = [1, unknownModule ? 999 : 3],
            Reason = "I would like to tutor these modules."
        };

        IActionResult result = await page.OnPostRequestModuleChangeAsync(default);

        if (unknownModule)
        {
            Assert.IsType<PageResult>(result);
            Assert.True(page.IsModulesTab);
            Assert.True(page.OpenModuleRequestModal);
            Assert.False(page.ModelState.IsValid);
            Assert.Empty(await context.TutorModuleChangeRequests.ToListAsync());
        }
        else
        {
            Assert.IsType<RedirectToPageResult>(result);
            Assert.True(page.ModelState.IsValid);
            var requestedModuleIds = await context.TutorModuleChangeRequests
                .OrderBy(request => request.ProgrammeModuleId)
                .Select(request => request.ProgrammeModuleId).ToArrayAsync();
            Assert.Equal([1, 3], requestedModuleIds);
        }
    }

    [Fact]
    public async Task ModulesTabKeepsApprovedModulesSeparateFromPendingRequestsAndHistory()
    {
        await using ApplicationDbContext context = await CreateContextAsync();
        context.TutorCourseModules.Add(new TutorCourseModule
        {
            TutorId = 1, ProgrammeModuleId = 1, IsActive = true
        });
        context.TutorModuleChangeRequests.AddRange(
            new TutorModuleChangeRequest
            {
                TutorId = 1, ProgrammeModuleId = 2,
                RequestType = TutorModuleChangeRequestType.Add,
                Status = TutorAccountRequestStatus.Pending
            },
            new TutorModuleChangeRequest
            {
                TutorId = 1, ProgrammeModuleId = 1,
                RequestType = TutorModuleChangeRequestType.Remove,
                Status = TutorAccountRequestStatus.Declined,
                ReviewNote = "Resolve your sessions first.",
                ReviewedAt = DateTime.UtcNow
            });
        await context.SaveChangesAsync();
        ProfileModel page = SetupPage(context);
        page.Tab = "modules";

        Assert.IsType<PageResult>(await page.OnGetAsync(default));

        Assert.True(page.IsModulesTab);
        Assert.Equal("PRG101", Assert.Single(page.ModulesAllowedToTutor).ModuleCode);
        Assert.Equal("DBS201", Assert.Single(page.PendingModuleRequests).ModuleCode);
        Assert.Equal("Resolve your sessions first.", Assert.Single(page.ReviewedModuleRequests).ReviewNote);
        Assert.False(page.OpenModuleRequestModal);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("modules", true)]
    [InlineData("Modules", true)]
    [InlineData("unknown", false)]
    public void ModulesTabOnlyActivatesForModules(string? tab, bool expected)
    {
        using var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        ProfileModel page = SetupPage(context);
        page.Tab = tab;

        Assert.Equal(expected, page.IsModulesTab);
    }

    [Fact]
    public async Task DeletePendingRequestRemovesItFromReviewWithoutChangingAssignmentsOrOtherRequests()
    {
        await using ApplicationDbContext context = await CreateContextAsync();
        context.TutorCourseModules.Add(new TutorCourseModule
        {
            TutorId = 1, ProgrammeModuleId = 1, IsActive = true
        });
        var request = new TutorModuleChangeRequest
        {
            TutorId = 1, ProgrammeModuleId = 1,
            RequestType = TutorModuleChangeRequestType.Remove,
            Status = TutorAccountRequestStatus.Pending
        };
        var otherRequest = new TutorModuleChangeRequest
        {
            TutorId = 1, ProgrammeModuleId = 2,
            RequestType = TutorModuleChangeRequestType.Add,
            Status = TutorAccountRequestStatus.Pending
        };
        context.TutorModuleChangeRequests.AddRange(request, otherRequest);
        await context.SaveChangesAsync();
        ProfileModel page = SetupPage(context);

        var redirect = Assert.IsType<RedirectToPageResult>(
            await page.OnPostDeleteModuleRequestAsync(request.TutorModuleChangeRequestId, default));

        Assert.Equal("modules", redirect.RouteValues!["Tab"]);
        Assert.Equal(true, page.TempData["ModuleRequestDeleted"]);
        Assert.Equal(otherRequest.TutorModuleChangeRequestId,
            (await context.TutorModuleChangeRequests.SingleAsync()).TutorModuleChangeRequestId);
        Assert.True((await context.TutorCourseModules.SingleAsync()).IsActive);
        await page.OnGetAsync(default);
        Assert.Equal(otherRequest.TutorModuleChangeRequestId, Assert.Single(page.PendingModuleRequests).RequestId);
    }

    [Theory]
    [InlineData(TutorAccountRequestStatus.Approved)]
    [InlineData(TutorAccountRequestStatus.Declined)]
    public async Task DeleteRequestPreservesReviewedRequests(TutorAccountRequestStatus status)
    {
        await using ApplicationDbContext context = await CreateContextAsync();
        var request = new TutorModuleChangeRequest
        {
            TutorId = 1, ProgrammeModuleId = 1, Status = status
        };
        context.TutorModuleChangeRequests.Add(request);
        await context.SaveChangesAsync();
        ProfileModel page = SetupPage(context);

        var redirect = Assert.IsType<RedirectToPageResult>(
            await page.OnPostDeleteModuleRequestAsync(request.TutorModuleChangeRequestId, default));

        Assert.Equal("modules", redirect.RouteValues!["Tab"]);
        Assert.NotNull(page.TempData["ModuleRequestDeleteError"]);
        Assert.Equal(status, (await context.TutorModuleChangeRequests.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(2, true, TutorStatus.Approved)]
    [InlineData(1, false, TutorStatus.Approved)]
    [InlineData(1, true, TutorStatus.Pending)]
    public async Task DeleteRequestRequiresActiveApprovedOwner(int currentUserId, bool isActive, TutorStatus status)
    {
        await using ApplicationDbContext context = await CreateContextAsync();
        Tutor tutor = await context.Tutors.SingleAsync();
        tutor.IsActive = isActive;
        tutor.Status = status;
        var request = new TutorModuleChangeRequest
        {
            TutorId = 1, ProgrammeModuleId = 1, Status = TutorAccountRequestStatus.Pending
        };
        context.TutorModuleChangeRequests.Add(request);
        await context.SaveChangesAsync();
        ProfileModel page = SetupPage(context, currentUserId);

        Assert.IsType<NotFoundResult>(await page.OnPostDeleteModuleRequestAsync(
            request.TutorModuleChangeRequestId, default));

        Assert.Equal(request.TutorModuleChangeRequestId,
            (await context.TutorModuleChangeRequests.SingleAsync()).TutorModuleChangeRequestId);
    }

    [Fact]
    public async Task DeleteMissingRequestReturnsNotFound()
    {
        await using ApplicationDbContext context = await CreateContextAsync();
        ProfileModel page = SetupPage(context);

        Assert.IsType<NotFoundResult>(await page.OnPostDeleteModuleRequestAsync(999, default));
    }

    private static ProfileModel SetupPage(ApplicationDbContext context, int currentUserId = 1)
    {
        var currentUser = new CurrentUser(
            currentUserId,
            "T1",
            "Test Tutor",
            "tutor@example.com",
            BcUserRole.Tutor);
        var page = new ProfileModel(
            context,
            new TestCurrentUserService(currentUser),
            new TestWebHostEnvironment(),
            NullLogger<ProfileModel>.Instance);
        var httpContext = new DefaultHttpContext();
        page.PageContext = new PageContext { HttpContext = httpContext };
        page.TempData = new TempDataDictionary(httpContext, new MemoryTempDataProvider());
        return page;
    }

    private static async Task<ApplicationDbContext> CreateContextAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new ApplicationDbContext(options);
        context.ProgrammesOfStudy.Add(new ProgrammeOfStudy { Id = 1, Name = "Computing" });
        context.ProgrammeModules.AddRange(
            new ProgrammeModule
            {
                ProgrammeModuleId = 1,
                ProgrammeId = 1,
                ModuleCode = "PRG101",
                ModuleName = "Programming",
                YearOfStudy = 1
            },
            new ProgrammeModule
            {
                ProgrammeModuleId = 2,
                ProgrammeId = 1,
                ModuleCode = "DBS201",
                ModuleName = "Databases",
                YearOfStudy = 2
            });
        context.Tutors.Add(new Tutor
        {
            TutorId = 1,
            BcUserId = 1,
            ProgrammeId = 1,
            BcUser = new BcUser
            {
                BcUserId = 1,
                PersonnelNumber = "T1",
                DisplayName = "Test Tutor",
                Email = "tutor@example.com"
            },
            Status = TutorStatus.Approved,
            ApplicationStage = TutorApplicationStage.Placement,
            IsActive = true,
            YearOfStudy = 3,
            ReasonForTutoring = "Reason",
            TeachingStyle = "Style",
            PreviousTutoringExperience = "Experience",
            CampusOfStudy = "Pretoria",
            DemonstrationVideoUrl = ""
        });
        await context.SaveChangesAsync();
        return context;
    }

    private sealed class TestCurrentUserService(CurrentUser user) : ICurrentUserService
    {
        public bool IsAuthenticated => true;
        public CurrentUser GetRequiredUser() => user;
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "BC_CampusLearn.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class MemoryTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) =>
            new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
