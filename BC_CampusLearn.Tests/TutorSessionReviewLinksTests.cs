using BC_CampusLearn.Authentication;
using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Pages.Tutors;
using BC_CampusLearn.Services.Sessions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BC_CampusLearn.Tests;

public class TutorSessionReviewLinksTests
{
    [Theory]
    [InlineData("student", 1, 2)]
    [InlineData("tutor", 1, 3)]
    public async Task ReviewLinksFilterCompletedSessionsForCurrentTutor(
        string filter, int first, int second)
    {
        await using var context = CreateContext();
        await SeedAsync(context);
        var page = new SessionsModel(context, new TutorUser(), new NoTransitions())
        {
            ReviewFilter = filter,
            SortBy = "student",
            SortDirection = "asc"
        };

        await page.OnGetAsync(default);

        Assert.Equal(2, page.PendingStudentReviewCount);
        Assert.Equal(2, page.PendingTutorReviewCount);
        Assert.Equal(new[] { first, second }, page.Sessions.Select(item => item.BookingId));
        Assert.True(page.HasActiveFilters);
        Assert.Equal(filter, page.GetRouteData("date")["ReviewFilter"]);
    }

    [Fact]
    public async Task WorkloadCountsRemainVisibleWhenListFiltersMatchNothing()
    {
        await using var context = CreateContext();
        await SeedAsync(context);
        var page = new SessionsModel(context, new TutorUser(), new NoTransitions())
        {
            ReviewFilter = "student",
            StudentFilter = "No match"
        };
        await page.OnGetAsync(default);
        Assert.Empty(page.Sessions);
        Assert.Equal(2, page.PendingStudentReviewCount);
        Assert.Equal(2, page.PendingTutorReviewCount);
    }

    [Fact]
    public async Task InvalidReviewFilterFallsBackToAllSessions()
    {
        await using var context = CreateContext();
        await SeedAsync(context);
        var page = new SessionsModel(context, new TutorUser(), new NoTransitions())
        {
            ReviewFilter = "unknown"
        };
        await page.OnGetAsync(default);
        Assert.Null(page.ReviewFilter);
        Assert.False(page.HasActiveFilters);
        Assert.Equal(6, page.Sessions.Count);
    }

    private static ApplicationDbContext CreateContext() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task SeedAsync(ApplicationDbContext context)
    {
        context.Tutors.Add(new Tutor
        {
            TutorId = 1, BcUserId = 1, Status = TutorStatus.Approved,
            IsActive = true, ReasonForTutoring = "Test", TeachingStyle = "Test",
            PreviousTutoringExperience = "Test", CampusOfStudy = "Pretoria",
            DemonstrationVideoUrl = "https://example.com/demo"
        });
        var module = new ProgrammeModule
        {
            ProgrammeModuleId = 1, ModuleCode = "TEST", ModuleName = "Test"
        };
        for (int id = 1; id <= 7; id++)
        {
            var booking = new Booking
            {
                BookingId = id, TutorId = id == 7 ? 2 : 1,
                ProgrammeModule = module, StudentName = $"Student {id}",
                Location = "Online", Duration = SessionDuration.OneHour,
                Status = id == 5 ? BookingStatus.Confirmed
                    : id == 6 ? BookingStatus.Cancelled : BookingStatus.Completed,
                ScheduledStartTime = DateTimeOffset.UtcNow.AddDays(-1)
            };
            if (id is 3 or 4)
                booking.StudentEvaluation = new StudentEvaluation { BookingId = id };
            if (id is 2 or 4)
                booking.TutorEvaluation = new TutorStudentEvaluation { BookingId = id };
            context.Bookings.Add(booking);
        }
        await context.SaveChangesAsync();
    }

    private sealed class TutorUser : ICurrentUserService
    {
        public bool IsAuthenticated => true;
        public CurrentUser GetRequiredUser() => new(1, null, "Tutor", null, BcUserRole.Tutor);
    }

    private sealed class NoTransitions : ISessionLifecycleService
    {
        public Task ProcessDueTransitionsAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public Task<SessionLifecycleResult> ConfirmAsync(int tutorId, int changedByBcUserId,
            int bookingId, string? meetingLink, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SessionLifecycleResult> DeclineAsync(int tutorId, int changedByBcUserId,
            int bookingId, string? reason, bool reopenAvailability, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SessionLifecycleResult> CancelByStudentAsync(int studentBcUserId,
            int bookingId, string? reason, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SessionLifecycleResult> StartAsync(int tutorId, int changedByBcUserId,
            int bookingId, SessionStartSource source, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
