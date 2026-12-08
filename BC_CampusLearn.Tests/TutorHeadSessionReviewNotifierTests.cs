using BC_CampusLearn.Data;
using BC_CampusLearn.Hubs;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Services.Notifications;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BC_CampusLearn.Tests;

public class TutorHeadSessionReviewNotifierTests
{
    [Fact]
    public void NotificationMigrationIsDiscoverable()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=unused")
            .Options;
        using var context = new ApplicationDbContext(options);

        Assert.Contains(
            "20261001120000_AddTutorHeadSessionReviewNotifications",
            context.Database.GetMigrations());
    }

    [Theory]
    [InlineData(null, null, 1, 1)]
    [InlineData(ReviewAlertChannel.InApp, ReviewAlertFrequency.PerSession, 1, 0)]
    [InlineData(ReviewAlertChannel.Email, ReviewAlertFrequency.PerSession, 0, 1)]
    [InlineData(ReviewAlertChannel.Both, ReviewAlertFrequency.Daily, 0, 0)]
    public async Task BothReviewsMarkSessionAvailableAndRespectDeliveryPreferences(
        ReviewAlertChannel? channel, ReviewAlertFrequency? frequency, int alerts, int emails)
    {
        var proxy = new RecordingClientProxy();
        var clients = new RecordingHubClients(proxy);
        await using ApplicationDbContext context = CreateContext();
        var tutorHead = new BcUser
        {
            BcUserId = 10, Role = BcUserRole.HeadOfTutors, Email = "head@example.test"
        };
        context.BcUsers.Add(tutorHead);
        if (channel.HasValue && frequency.HasValue)
        {
            context.TutorHeadReviewAlertPreferences.Add(new()
            {
                User = tutorHead, Channel = channel.Value, Frequency = frequency.Value
            });
        }
        var programme = new ProgrammeOfStudy { Name = "Computing" };
        var module = new ProgrammeModule
        {
            Programme = programme, ModuleCode = "CMP101", ModuleName = "Computing"
        };
        context.Bookings.Add(new Booking
        {
            BookingId = 42,
            Status = BookingStatus.Completed,
            ProgrammeModule = module,
            TutorCourseModule = new TutorCourseModule
            {
                ProgrammeModule = module,
                Tutor = new Tutor
                {
                    BcUser = new BcUser { DisplayName = "Tutor" },
                    Programme = programme,
                    YearOfStudy = 2,
                    ReasonForTutoring = "Test",
                    TeachingStyle = "Test",
                    PreviousTutoringExperience = "Test",
                    CampusOfStudy = "Pretoria",
                    DemonstrationVideoUrl = ""
                }
            },
            StudentEvaluation = new StudentEvaluation(),
            TutorEvaluation = new TutorStudentEvaluation()
        });
        await context.SaveChangesAsync();
        DateTimeOffset now = new(
            2026, 10, 1, 10, 0, 0, TimeSpan.Zero);
        var notifier = new TutorHeadSessionReviewNotifier(
            context,
            new TestHubContext(clients),
            new FixedTimeProvider(now),
            NullLogger<TutorHeadSessionReviewNotifier>.Instance);

        await notifier.NotifyIfAvailableAsync(42, CancellationToken.None);

        Assert.Equal(
            now,
            context.Bookings.Single().TutorHeadReviewAvailableAt);
        Assert.Equal(SessionHub.TutorHeadsGroupName, clients.GroupName);
        Assert.Equal("SessionReviewAvailable", proxy.MethodName);
        Assert.Equal(alerts, await context.UserNotifications.CountAsync());
        Assert.Equal(emails, await context.EmailNotificationOutbox.CountAsync());
    }

    [Theory]
    [InlineData(ReviewAlertChannel.Both, 1, 1)]
    [InlineData(ReviewAlertChannel.InApp, 1, 0)]
    [InlineData(ReviewAlertChannel.Email, 0, 1)]
    public async Task DailySummaryCountsOnlyTheClosedLocalDayAndSkipsEmptyDays(
        ReviewAlertChannel channel, int alerts, int emails)
    {
        await using var context = CreateContext();
        var day = new DateOnly(2026, 10, 1);
        DateTimeOffset start = new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(2));
        var tutorHead = new BcUser
        {
            BcUserId = 10, Role = BcUserRole.HeadOfTutors, Email = "head@example.test"
        };
        context.TutorHeadReviewAlertPreferences.Add(new()
        {
            User = tutorHead, Channel = channel, Frequency = ReviewAlertFrequency.Daily,
            DailySince = start.AddHours(8), NextDigestDate = day
        });
        context.Bookings.AddRange(
            new Booking { TutorHeadReviewAvailableAt = start.AddHours(7) },
            new Booking { TutorHeadReviewAvailableAt = start.AddHours(8) },
            new Booking { TutorHeadReviewAvailableAt = start.AddDays(1).AddTicks(-1) },
            new Booking { TutorHeadReviewAvailableAt = start.AddDays(2) });
        await context.SaveChangesAsync();

        await TutorHeadReviewDigestWorker.QueueDueDigestsAsync(
            context, start.AddDays(1).AddMinutes(4), CancellationToken.None);
        Assert.Empty(context.UserNotifications);
        Assert.Empty(context.EmailNotificationOutbox);

        DateTimeOffset run = start.AddDays(2).AddMinutes(5);
        await TutorHeadReviewDigestWorker.QueueDueDigestsAsync(context, run, CancellationToken.None);
        await TutorHeadReviewDigestWorker.QueueDueDigestsAsync(context, run, CancellationToken.None);
        await TutorHeadReviewDigestWorker.QueueDueDigestsAsync(context, run, CancellationToken.None);

        Assert.Equal(alerts, await context.UserNotifications.CountAsync());
        Assert.Equal(emails, await context.EmailNotificationOutbox.CountAsync());
        Assert.All(context.UserNotifications, notification =>
            Assert.Contains("2 sessions became ready", notification.Message));
        Assert.All(context.EmailNotificationOutbox, email =>
            Assert.Contains("2 sessions became ready", email.Body));
        Assert.Equal(day.AddDays(2), context.TutorHeadReviewAlertPreferences.Single().NextDigestDate);
    }

    [Fact]
    public async Task MissingReviewDoesNotNotifyTutorHeads()
    {
        var proxy = new RecordingClientProxy();
        var clients = new RecordingHubClients(proxy);
        await using ApplicationDbContext context = CreateContext();
        context.Bookings.Add(new Booking
        {
            BookingId = 42,
            Status = BookingStatus.Completed,
            StudentEvaluation = new StudentEvaluation()
        });
        await context.SaveChangesAsync();
        var notifier = new TutorHeadSessionReviewNotifier(
            context,
            new TestHubContext(clients),
            new FixedTimeProvider(DateTimeOffset.UtcNow),
            NullLogger<TutorHeadSessionReviewNotifier>.Instance);

        await notifier.NotifyIfAvailableAsync(42, CancellationToken.None);

        Assert.Null(context.Bookings.Single().TutorHeadReviewAvailableAt);
        Assert.Null(proxy.MethodName);
    }

    private static ApplicationDbContext CreateContext() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestHubContext(IHubClients clients)
        : IHubContext<SessionHub>
    {
        public IHubClients Clients { get; } = clients;
        public IGroupManager Groups { get; } = new TestGroupManager();
    }

    private sealed class RecordingClientProxy : IClientProxy
    {
        public string? MethodName { get; private set; }

        public Task SendCoreAsync(
            string method,
            object?[] args,
            CancellationToken cancellationToken = default)
        {
            MethodName = method;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingHubClients(IClientProxy proxy)
        : IHubClients
    {
        public string? GroupName { get; private set; }
        public IClientProxy All => proxy;
        public IClientProxy AllExcept(IReadOnlyList<string> ids) => proxy;
        public IClientProxy Client(string id) => proxy;
        public IClientProxy Clients(IReadOnlyList<string> ids) => proxy;

        public IClientProxy Group(string groupName)
        {
            GroupName = groupName;
            return proxy;
        }

        public IClientProxy GroupExcept(
            string groupName,
            IReadOnlyList<string> ids) => proxy;
        public IClientProxy Groups(IReadOnlyList<string> names) => proxy;
        public IClientProxy User(string id) => proxy;
        public IClientProxy Users(IReadOnlyList<string> ids) => proxy;
    }

    private sealed class TestGroupManager : IGroupManager
    {
        public Task AddToGroupAsync(
            string connectionId,
            string groupName,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RemoveFromGroupAsync(
            string connectionId,
            string groupName,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
