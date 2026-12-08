using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace BC_CampusLearn.Services.Notifications;

public sealed class TutorHeadReviewDigestWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<TutorHeadReviewDigestWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), timeProvider);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await QueueDueDigestsAsync(context, timeProvider.GetUtcNow(), stoppingToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another worker or a settings change won the race. Reload on the next tick.
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Session review summaries could not be queued.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public static async Task QueueDueDigestsAsync(
        ApplicationDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var offset = NotificationEmailQueue.SouthAfricaOffset;
        // Give session-review transactions at midnight time to commit.
        DateOnly closedBefore = DateOnly.FromDateTime(now.ToOffset(offset).AddMinutes(-5).DateTime);
        var preferences = await context.TutorHeadReviewAlertPreferences
            .Include(item => item.User)
            .Where(item => item.Frequency == ReviewAlertFrequency.Daily &&
                item.NextDigestDate < closedBefore &&
                item.User.Role == BcUserRole.HeadOfTutors &&
                item.User.IsAdministrativeAccessActive)
            .ToListAsync(cancellationToken);

        foreach (var preference in preferences)
        {
            DateOnly day = preference.NextDigestDate!.Value;
            DateTimeOffset start = new(day.ToDateTime(TimeOnly.MinValue), offset);
            DateTimeOffset end = start.AddDays(1);
            if (preference.DailySince > start)
            {
                start = preference.DailySince.Value;
            }
            int count = await context.Bookings.CountAsync(booking =>
                booking.TutorHeadReviewAvailableAt >= start &&
                booking.TutorHeadReviewAvailableAt < end, cancellationToken);

            if (count > 0)
            {
                QueueDigest(context, preference, day, count, now);
            }

            // Advance even for empty days. The marker and both channels save together.
            preference.NextDigestDate = day.AddDays(1);
        }

        if (preferences.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    private static void QueueDigest(ApplicationDbContext context,
        TutorHeadReviewAlertPreference preference, DateOnly day, int count, DateTimeOffset now)
    {
        const string title = "Daily session review summary";
        const string path = "/TutorHead/SessionReviews?ReviewStatusFilter=awaiting";
        string sessions = count == 1 ? "1 session became" : $"{count} sessions became";
        string message = $"{sessions} ready for review on {day:dd MMM yyyy}.";

        if (preference.Channel != ReviewAlertChannel.Email)
        {
            context.UserNotifications.Add(new UserNotification
            {
                RecipientBcUserId = preference.BcUserId,
                Title = title,
                Message = message,
                LinkUrl = path,
                CreatedAt = now
            });
        }
        if (preference.Channel != ReviewAlertChannel.InApp)
        {
            NotificationEmailQueue.Add(context,
                FormattableString.Invariant($"tutor-head-review-digest:{preference.BcUserId}:{day:yyyy-MM-dd}"),
                preference.User.Email, preference.User.DisplayName, title,
                $"{NotificationEmailQueue.Greeting(preference.User.DisplayName)}{Environment.NewLine}{Environment.NewLine}{message}",
                path, now);
        }
    }
}
