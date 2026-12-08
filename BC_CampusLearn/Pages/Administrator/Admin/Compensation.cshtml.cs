using System.Globalization;
using BC_CampusLearn.Authentication;
using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Services.Settings;
using BC_CampusLearn.Services.Compensation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BC_CampusLearn.Pages.Administrator.Admin;

[Authorize(Roles = nameof(BcUserRole.SuperAdmin))]
public class CompensationModel(
    ApplicationDbContext context,
    ICurrentUserService currentUserService,
    TimeProvider timeProvider) : PageModel
{
    public static readonly TimeSpan CampusOffset = TimeSpan.FromHours(2);
    public const int PageSize = 11;

    [BindProperty(SupportsGet = true)]
    public string? Period { get; set; } = "current";
    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }
    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }
    [BindProperty(SupportsGet = true)]
    public int TutorPage { get; set; } = 1;
    [BindProperty(SupportsGet = true)]
    public string? PaymentDate { get; set; }
    [BindProperty(SupportsGet = true)]
    public bool FullExportHash { get; set; }
    public bool ShowPaymentDateModal { get; private set; }
    public string? PaymentDateError { get; private set; }
    public int TotalPages { get; private set; } = 1;

    public DateOnly PeriodStart { get; private set; }
    public DateOnly PeriodEnd { get; private set; }
    public string CurrencyCode { get; private set; } = "ZAR";
    public string PeriodLabel => $"{PeriodStart:dd MMM yyyy} – {PeriodEnd:dd MMM yyyy}";
    public IReadOnlyList<EarningSession> Sessions { get; private set; } = [];
    public IReadOnlyList<TutorEarnings> Tutors { get; private set; } = [];
    public IReadOnlyList<TutorEarnings> PagedTutors { get; private set; } = [];
    public int ApprovedSessionCount => Sessions.Count;
    public int TutorCount => Tutors.Count;
    public int UnpricedSessionCount => Sessions.Count(session => session.Amount is null);
    public decimal? TotalEarnings => UnpricedSessionCount > 0 ? null : Sessions.Sum(session => session.Amount ?? 0m);
    public bool CanExport => ModelState.IsValid && UnpricedSessionCount == 0;

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (currentUserService.GetRequiredUser().Role != BcUserRole.SuperAdmin) return Forbid();
        await LoadAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnGetDownloadAsync(CancellationToken cancellationToken)
    {
        if (currentUserService.GetRequiredUser().Role != BcUserRole.SuperAdmin) return Forbid();
        await LoadAsync(cancellationToken);
        if (!ModelState.IsValid) return Page();
        if (UnpricedSessionCount > 0)
        {
            ModelState.AddModelError(string.Empty,
                "Set the tutor payment amount in Settings before downloading this report.");
            return Page();
        }

        if (!DateOnly.TryParseExact(PaymentDate, ["dd-MM-yyyy", "ddMMyyyy"], CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var paymentDate))
        {
            ShowPaymentDateModal = true;
            if (PaymentDate is not null || ModelState.ContainsKey(nameof(PaymentDate)))
                PaymentDateError = "Enter a valid payment date in dd-mm-yyyy format.";
            return Page();
        }

        var tutorIds = Tutors.Select(tutor => tutor.TutorId).ToList();
        var banking = await context.TutorBankingDetails.AsNoTracking()
            .Where(details => tutorIds.Contains(details.TutorId))
            .ToDictionaryAsync(details => details.TutorId, cancellationToken);
        var personalNames = await context.TutorPersonalInformation.AsNoTracking()
            .Where(info => tutorIds.Contains(info.TutorId))
            .Select(info => new { info.TutorId, info.FullNames, info.Surname })
            .ToDictionaryAsync(info => info.TutorId, cancellationToken);
        var exportTutors = Tutors.Select(tutor =>
        {
            var personalName = personalNames.GetValueOrDefault(tutor.TutorId);
            return tutor with
            {
                Name = ExportName(tutor.Name, personalName?.FullNames, personalName?.Surname),
                BankingDetails = banking.GetValueOrDefault(tutor.TutorId)
            };
        }).ToList();

        return File(CompensationWorkbook.Create(PeriodEnd, exportTutors, paymentDate, fullHash: FullExportHash),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Tutor-compensation_{PeriodStart:yyyy-MM-dd}_to_{PeriodEnd:yyyy-MM-dd}.xlsx");
    }

    private static string ExportName(string displayName, string? fullNames, string? surname)
    {
        bool hasHrName = !string.IsNullOrWhiteSpace(fullNames) && !string.IsNullOrWhiteSpace(surname);
        // Older HR prefills split the display name at its last space, even when it was surname-first.
        bool matchesDisplayName = string.Equals(displayName.Trim(), $"{fullNames?.Trim()} {surname?.Trim()}",
            StringComparison.OrdinalIgnoreCase);
        int comma = displayName.IndexOf(", ", StringComparison.Ordinal);
        if (comma > 0 && (!hasHrName || matchesDisplayName))
        {
            string displaySurname = displayName[..comma].Trim();
            string firstName = FirstWord(displayName[(comma + 1)..]);
            if (displaySurname.Length > 0 && firstName.Length > 0)
                return $"{firstName} {displaySurname}";
        }

        if (hasHrName)
        {
            return $"{FirstWord(fullNames!)} {surname!.Trim()}";
        }

        string[] parts = displayName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? $"{parts[0]} {parts[^1]}" : parts.FirstOrDefault() ?? "";
    }

    private static string FirstWord(string name) =>
        name.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var settings = await context.PlatformSettings.AsNoTracking()
            .SingleAsync(settings => settings.PlatformSettingsId == PlatformSettings.SingletonId,
                cancellationToken);
        CurrencyCode = settings.CurrencyCode;
        DateOnly today = DateOnly.FromDateTime(timeProvider.GetUtcNow().ToOffset(CampusOffset).DateTime);
        var configured = settings.IsAdminSessionReviewDeadlineRecurring
            ? MonthlyReviewPeriod.Resolve(settings.AdminSessionReviewPeriodStartDate,
                settings.AdminSessionReviewDeadline, settings.UseLastDayOfMonthForAdminSessionReviewDeadline, today)
            : new ReviewPeriodWindow(settings.AdminSessionReviewPeriodStartDate,
                settings.AdminSessionReviewDeadline, settings.AdminSessionReviewDeadline);

        if (Period == "custom")
        {
            if (!From.HasValue || !To.HasValue)
                ModelState.AddModelError(string.Empty, "Choose both a start date and an end date.");
            else if (From > To)
                ModelState.AddModelError(string.Empty, "The start date must be on or before the end date.");
            PeriodStart = From ?? configured.StartDate;
            PeriodEnd = To ?? configured.EndDate;
        }
        else
        {
            Period = "current";
            PeriodStart = configured.StartDate;
            PeriodEnd = configured.EndDate;
            From = PeriodStart;
            To = PeriodEnd;
        }
        if (PeriodEnd == DateOnly.MaxValue || PeriodStart > PeriodEnd)
            ModelState.AddModelError(string.Empty, "Choose a valid date period ending before 31 December 9999.");
        if (!ModelState.IsValid) return;

        var start = new DateTimeOffset(PeriodStart.ToDateTime(TimeOnly.MinValue), CampusOffset);
        var end = new DateTimeOffset(PeriodEnd.AddDays(1).ToDateTime(TimeOnly.MinValue), CampusOffset);
        Sessions = await context.Bookings.AsNoTracking()
            .Where(booking => booking.Status == BookingStatus.Completed &&
                booking.SuperAdminSessionReview != null && booking.SuperAdminSessionReview.IsAccepted &&
                (booking.CompletedAt ?? booking.ScheduledStartTime) >= start &&
                (booking.CompletedAt ?? booking.ScheduledStartTime) < end)
            .OrderBy(booking => booking.CompletedAt ?? booking.ScheduledStartTime)
            .ThenBy(booking => booking.BookingId)
            .Select(booking => new EarningSession(booking.BookingId, booking.TutorId,
                booking.TutorCourseModule.Tutor.BcUser.DisplayName,
                booking.TutorCourseModule.Tutor.BcUser.PersonnelNumber ?? "",
                booking.TutorCourseModule.Tutor.BcUser.Email ?? "",
                booking.TutorCourseModule.Tutor.CampusOfStudy,
                booking.ProgrammeModule.ModuleCode,
                booking.CompletedAt ?? booking.ScheduledStartTime,
                booking.SuperAdminSessionReview!.RecordedAt,
                booking.SuperAdminSessionReview.CompensationAmount,
                booking.TutorCourseModule.Tutor.BcUser.Role))
            .ToListAsync(cancellationToken);

        Tutors = Sessions.GroupBy(session => session.TutorId)
            .Select(group => new TutorEarnings(group.Key, group.First().TutorName,
                group.First().PersonnelNumber, group.First().Email, group.First().Campus,
                group.Count(), group.Any(session => session.Amount is null)
                    ? null : group.Sum(session => session.Amount ?? 0m), group.First().TutorRole))
            .OrderBy(tutor => tutor.Name).ThenBy(tutor => tutor.TutorId).ToList();
        var tutorIds = Tutors.Select(tutor => tutor.TutorId).ToList();
        var branchCodes = await context.TutorBankingDetails.AsNoTracking()
            .Where(details => tutorIds.Contains(details.TutorId))
            .ToDictionaryAsync(details => details.TutorId, details => details.BranchCode,
                cancellationToken);
        Tutors = Tutors.Select(tutor => tutor with
        {
            BranchCode = branchCodes.GetValueOrDefault(tutor.TutorId) ?? string.Empty
        }).ToList();
        TotalPages = Math.Max(1, (int)Math.Ceiling(Tutors.Count / (double)PageSize));
        TutorPage = Math.Clamp(TutorPage, 1, TotalPages);
        PagedTutors = Tutors.Skip((TutorPage - 1) * PageSize).Take(PageSize).ToList();
    }

    public sealed record TutorEarnings(int TutorId, string Name, string PersonnelNumber,
        string Email, string Campus, int ApprovedSessions, decimal? Earnings, BcUserRole TutorRole = BcUserRole.Tutor)
    {
        public TutorBankingDetails? BankingDetails { get; init; }
        public string BranchCode { get; init; } = string.Empty;
        public string RoleLabel => TutorRole switch
        {
            BcUserRole.HeadOfTutors => "Head of Tutor",
            BcUserRole.SeniorTutor => "Senior Tutor",
            _ => "Tutor"
        };
    }
    public sealed record EarningSession(int BookingId, int TutorId, string TutorName,
        string PersonnelNumber, string Email, string Campus, string ModuleCode,
        DateTimeOffset SessionDate, DateTimeOffset ApprovedAt, decimal? Amount, BcUserRole TutorRole = BcUserRole.Tutor);
}
