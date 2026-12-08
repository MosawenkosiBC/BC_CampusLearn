using System.Globalization;
using System.Net.Mail;
using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace BC_CampusLearn.Services.Notifications;

public static class NotificationEmailQueue
{
    private static readonly CultureInfo SouthAfricanEnglish =
        CultureInfo.GetCultureInfo("en-ZA");

    internal static readonly TimeSpan SouthAfricaOffset = TimeSpan.FromHours(2);

    public static void Add(
        ApplicationDbContext context,
        string eventKey,
        string? recipientEmail,
        string? recipientName,
        string subject,
        string body,
        string? actionPath,
        DateTimeOffset createdAt)
    {
        if (!TryNormalizeEmail(recipientEmail, out _))
        {
            return;
        }

        // A notification can already exist even if a booking has been restored
        // to an earlier status. Preserve its delivery state instead of inserting
        // the same event again and rolling back the accompanying status change.
        if (context.EmailNotificationOutbox.Local.Any(item =>
                item.EventKey == eventKey) ||
            context.EmailNotificationOutbox.AsNoTracking().Any(item =>
                item.EventKey == eventKey))
        {
            return;
        }

        AddNewEvent(context, eventKey, recipientEmail, recipientName, subject,
            body, actionPath, createdAt);
    }

    // Use only when the caller creates a fresh event key that cannot already
    // exist, such as an event containing a newly generated announcement ID.
    public static void AddNewEvent(
        ApplicationDbContext context,
        string eventKey,
        string? recipientEmail,
        string? recipientName,
        string subject,
        string body,
        string? actionPath,
        DateTimeOffset createdAt)
    {
        if (!TryNormalizeEmail(recipientEmail, out string email))
        {
            return;
        }

        context.EmailNotificationOutbox.Add(new EmailNotificationOutbox
        {
            EventKey = eventKey,
            RecipientEmail = email,
            RecipientName = CleanName(recipientName),
            Subject = subject,
            Body = body,
            ActionPath = actionPath,
            CreatedAt = createdAt,
            NextAttemptAt = createdAt
        });
    }

    internal static bool TryNormalizeEmail(string? recipientEmail, out string email)
    {
        email = recipientEmail?.Trim() ?? string.Empty;
        return MailAddress.TryCreate(email, out MailAddress? address) &&
            string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase);
    }

    public static string Greeting(string? name) =>
        $"Hello {CleanName(name)},";

    public static string SessionDetails(
        string moduleCode,
        string moduleName,
        DateTimeOffset scheduledStart,
        string location) =>
        $"Module: {FormatModule(moduleCode, moduleName)}{Environment.NewLine}" +
        $"Date: {FormatTime(scheduledStart)} SAST{Environment.NewLine}" +
        $"Location: {location}";

    public static string FormatModule(string moduleCode, string moduleName) =>
        !string.IsNullOrWhiteSpace(moduleCode) &&
        !string.IsNullOrWhiteSpace(moduleName)
            ? $"{moduleCode} - {moduleName}"
            : !string.IsNullOrWhiteSpace(moduleCode)
                ? moduleCode
                : !string.IsNullOrWhiteSpace(moduleName)
                    ? moduleName
                    : "Tutoring session";

    public static string FormatTime(DateTimeOffset value) =>
        value.ToOffset(SouthAfricaOffset).ToString(
            "dddd, d MMMM yyyy 'at' HH:mm",
            SouthAfricanEnglish);

    private static string CleanName(string? name)
    {
        string value = name?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return "there";
        }

        int separator = value.IndexOf(' ');
        return separator > 0 ? value[..separator] : value;
    }
}
