using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Authentication;
using BC_CampusLearn.Services.Tutors;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace BC_CampusLearn.Pages.Administrator.Tutors;

public class ProfileModel(ApplicationDbContext context, ICurrentUserService? currentUserService = null,
    TimeProvider? timeProvider = null) : PageModel
{
    // Temporary capture access for existing tutors; remove this and the save handler
    // when banking details are managed exclusively by tutors.
    public bool CanEditBankingDetails => currentUserService?.GetRequiredUser().Role is BcUserRole.Admin or BcUserRole.SuperAdmin;
    [BindProperty]
    public BankingDetailsInput? BankingInput { get; set; }
    [TempData]
    public string? BankingMessage { get; set; }
    public bool ShowBankingModal { get; private set; }

    public sealed class BankingDetailsInput
    {
        [Required, StringLength(200), Display(Name = "Account holder")]
        public string? AccountHolder { get; set; }
        [Required, StringLength(50), Display(Name = "Recipient account number")]
        public string? RecipientAccountNumber { get; set; }
        [Required, StringLength(50), Display(Name = "Account type")]
        public string? AccountType { get; set; }
        [Required, StringLength(20), Display(Name = "Branch code")]
        public string? BranchCode { get; set; }
        [Required, StringLength(150), Display(Name = "Bank name")]
        public string? BankName { get; set; }
    }

    public async Task<IActionResult> OnPostSaveBankingAsync(int id, CancellationToken cancellationToken)
    {
        if (!CanEditBankingDetails) return Forbid();
        if (!await context.Tutors.AnyAsync(tutor => tutor.TutorId == id, cancellationToken))
            return NotFound();

        // Only validate this form; session filters and deregistration have
        // separate inputs and must not prevent banking details from being saved.
        foreach (var key in ModelState.Keys.Where(key =>
            key != nameof(BankingInput) &&
            !key.StartsWith(nameof(BankingInput) + ".", StringComparison.Ordinal)).ToList())
            ModelState.Remove(key);
        Period = Period?.ToLowerInvariant() is "day" or "week" or "month" or "custom"
            ? Period.ToLowerInvariant() : "month";
        if (BankingInput is null)
            ModelState.AddModelError(nameof(BankingInput), "Enter the banking details.");
        if (!ModelState.IsValid)
        {
            var result = await OnGetAsync(id, cancellationToken);
            ShowBankingModal = true;
            return result;
        }

        var banking = await context.TutorBankingDetails.SingleOrDefaultAsync(
            details => details.TutorId == id, cancellationToken);
        if (banking is null)
        {
            banking = new TutorBankingDetails { TutorId = id };
            context.TutorBankingDetails.Add(banking);
        }
        banking.AccountHolder = BankingInput!.AccountHolder!.Trim();
        banking.RecipientAccountNumber = BankingInput.RecipientAccountNumber!.Trim();
        banking.AccountType = BankingInput.AccountType!.Trim();
        banking.BranchCode = BankingInput.BranchCode!.Trim();
        banking.BankName = BankingInput.BankName!.Trim();
        await context.SaveChangesAsync(cancellationToken);
        BankingMessage = "Banking details saved.";
        return RedirectToPage(new { id, returnUrl = CompensationReturnUrl,
            Period, StartDate, EndDate, SessionPage });
    }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? CompensationReturnUrl =>
        ReturnUrl is not null &&
        (ReturnUrl.Equals("/Administrator/Admin/Compensation", StringComparison.OrdinalIgnoreCase) ||
         ReturnUrl.StartsWith("/Administrator/Admin/Compensation?", StringComparison.OrdinalIgnoreCase)) &&
        !ReturnUrl.Any(char.IsControl) && !ReturnUrl.Contains('\\')
            ? ReturnUrl : null;

    [BindProperty, Required, StringLength(1000)]
    public string? DeregistrationReason { get; set; }
    [TempData]
    public string? DeregistrationMessage { get; set; }
    [TempData]
    public string? DeregistrationError { get; set; }
    public int OpenSessions { get; private set; }

    public async Task<IActionResult> OnPostDeregisterAsync(int id, CancellationToken cancellationToken)
    {
        if (currentUserService is null) return Forbid();
        var error = await new TutorDeregistrationService(context, timeProvider ?? TimeProvider.System)
            .DeregisterAsync(id, currentUserService.GetRequiredUser(), DeregistrationReason, cancellationToken);
        if (error is not null) DeregistrationError = error;
        else DeregistrationMessage = "Tutor deregistered. Their session history and conversations have been preserved, and a thank-you notification has been sent.";
        return RedirectToPage(new { id, returnUrl = CompensationReturnUrl });
    }
    public Tutor Tutor { get; private set; } = null!;
    public bool HasPersonalInformationForm { get; private set; }
    public int CompletedSessions { get; private set; }
    public int ModuleChangeRequests { get; private set; }
    public int PendingStudentReviews { get; private set; }
    public int PendingTutorReviews { get; private set; }
    [BindProperty(SupportsGet = true)]
    public string? Period { get; set; } = "month";
    [BindProperty(SupportsGet = true)]
    public DateOnly? StartDate { get; set; }
    [BindProperty(SupportsGet = true)]
    public DateOnly? EndDate { get; set; }
    public string? DateFilterError { get; private set; }
    public string PeriodLabel { get; private set; } = string.Empty;
    public double? AverageRating { get; private set; }
    public int ReviewCount { get; private set; }
    public IReadOnlyList<ModuleCompletion> TopModules { get; private set; } = [];
    public sealed record ModuleCompletion(string Code, string Name, int Count);
    public IReadOnlyList<Booking> RecentSessions { get; private set; } = [];
    [BindProperty(SupportsGet = true)]
    public int SessionPage { get; set; } = 1;
    public int TotalSessionPages { get; private set; }
    public const int SessionPageSize = 5;

    public async Task<IActionResult> OnGetPersonalInformationPdfAsync(
        int id, [FromServices] ITutorPersonalInformationPdf pdf, CancellationToken cancellationToken)
    {
        var document = await CompletedPersonalInformationForm(id)
            .Select(tutor => new
            {
                tutor.BcUser.PersonnelNumber,
                tutor.BcUser.DisplayName,
                Data = new TutorPersonalInformationPdfData(
                    tutor.PersonalInformation!, tutor.BankingDetails!,
                    tutor.BcUser.Email ?? string.Empty, tutor.PhoneNumber ?? string.Empty)
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (document is null) return NotFound();

        Response.Headers.CacheControl = "no-store";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline")
        {
            FileNameStar = TutorPersonalInformationPdf.BuildFileName(document.PersonnelNumber, document.DisplayName)
        }.ToString();
        return File(pdf.Create(document.Data), "application/pdf");
    }

    private IQueryable<Tutor> CompletedPersonalInformationForm(int id) => context.Tutors
        .AsNoTracking()
        .Where(tutor => tutor.TutorId == id && tutor.BankingDetails != null &&
            tutor.PersonalInformation != null && tutor.PersonalInformation.SignedAt != null);

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        var tutor = await context.Tutors
            .AsNoTracking()
            .Include(item => item.BcUser)
            .Include(item => item.BankingDetails)
            .Include(item => item.Programme)
            .Include(item => item.DeregistrationHistory)
            .Include(item => item.TutorCourseModules.Where(a => a.IsActive))
                .ThenInclude(item => item.ProgrammeModule)
            .FirstOrDefaultAsync(item => item.TutorId == id, cancellationToken);

        if (tutor is null)
        {
            return NotFound();
        }

        Tutor = tutor;
        HasPersonalInformationForm = await CompletedPersonalInformationForm(id).AnyAsync(cancellationToken);
        BankingInput ??= new BankingDetailsInput
        {
            AccountHolder = tutor.BankingDetails?.AccountHolder,
            RecipientAccountNumber = tutor.BankingDetails?.RecipientAccountNumber,
            AccountType = tutor.BankingDetails?.AccountType,
            BranchCode = tutor.BankingDetails?.BranchCode,
            BankName = tutor.BankingDetails?.BankName
        };
        DeregistrationReason = "The tutor has completed their tutoring term.";
        OpenSessions = await context.Bookings.CountAsync(b => b.TutorId == id &&
            (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.InProgress),
            cancellationToken);
        var bookings = context.Bookings.AsNoTracking().Where(item => item.TutorId == id);
        var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(2));
        Period = Period?.ToLowerInvariant() is "day" or "week" or "month" or "custom" ? Period.ToLowerInvariant() : "month";
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        var periodStart = Period switch
        {
            "day" => today,
            "week" => today.AddDays(-((int)today.DayOfWeek + 6) % 7),
            _ => new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, now.Offset)
        };
        var periodEnd = Period switch
        {
            "day" => periodStart.AddDays(1),
            "week" => periodStart.AddDays(7),
            _ => periodStart.AddMonths(1)
        };
        DateFilterError = null;
        if (Period == "custom")
        {
            if (!ModelState.IsValid || !StartDate.HasValue || !EndDate.HasValue
                || StartDate > EndDate || StartDate <= DateOnly.MinValue || EndDate >= DateOnly.MaxValue)
            {
                DateFilterError = "Choose valid start and end dates, with the end on or after the start. Showing this month until a valid range is applied.";
            }
            else
            {
                periodStart = new DateTimeOffset(StartDate.Value.ToDateTime(TimeOnly.MinValue), now.Offset);
                periodEnd = new DateTimeOffset(EndDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), now.Offset);
            }
        }
        else
        {
            StartDate = DateOnly.FromDateTime(periodStart.DateTime);
            EndDate = DateOnly.FromDateTime(periodEnd.AddDays(-1).DateTime);
        }
        PeriodLabel = Period switch
        {
            "custom" when DateFilterError is null => $"{periodStart:dd MMM yyyy} – {periodEnd.AddDays(-1):dd MMM yyyy}",
            "day" => now.ToString("dd MMMM yyyy"),
            "week" => $"{periodStart:dd MMM yyyy} – {periodEnd.AddDays(-1):dd MMM yyyy}",
            _ => now.ToString("MMMM yyyy")
        };
        // Use the session date displayed in the table; completion can be recorded later.
        var periodBookings = bookings.Where(item => item.ScheduledStartTime >= periodStart
            && item.ScheduledStartTime < periodEnd);
        var completedBookings = periodBookings.Where(item => item.Status == BookingStatus.Completed);
        CompletedSessions = await completedBookings.CountAsync(cancellationToken);
        PendingStudentReviews = await completedBookings.CountAsync(item => item.StudentEvaluation == null, cancellationToken);
        PendingTutorReviews = await completedBookings.CountAsync(item => item.TutorEvaluation == null, cancellationToken);
        var submittedStart = periodStart.UtcDateTime;
        var submittedEnd = periodEnd.UtcDateTime;
        ModuleChangeRequests = await context.TutorModuleChangeRequests.CountAsync(item => item.TutorId == id
            && item.Status == TutorAccountRequestStatus.Pending
            && item.SubmittedAt >= submittedStart && item.SubmittedAt < submittedEnd, cancellationToken);
        var ratings = await completedBookings
            .Where(item => item.StudentEvaluation != null)
            .Select(item => (double)item.StudentEvaluation!.ModeRating)
            .ToListAsync(cancellationToken);
        ReviewCount = ratings.Count;
        AverageRating = ratings.Count > 0 ? ratings.Average() : null;
        var topModules = await completedBookings
            .GroupBy(item => new { item.ProgrammeModuleId, item.ProgrammeModule.ModuleCode, item.ProgrammeModule.ModuleName })
            .Select(group => new { Code = group.Key.ModuleCode, Name = group.Key.ModuleName, Count = group.Count() })
            .OrderByDescending(item => item.Count).ThenBy(item => item.Code)
            .Take(5).ToListAsync(cancellationToken);
        TopModules = topModules.Select(item => new ModuleCompletion(item.Code, item.Name, item.Count)).ToList();
        var visibleSessions = periodBookings.Where(item => item.Status == BookingStatus.Completed || item.Status == BookingStatus.Cancelled);
        var sessionCount = await visibleSessions.CountAsync(cancellationToken);
        TotalSessionPages = Math.Max(1, (int)Math.Ceiling(sessionCount / (double)SessionPageSize));
        SessionPage = Math.Clamp(SessionPage, 1, TotalSessionPages);
        // Tutor Head reviews are not persisted yet, so the three-review tier is currently empty.
        RecentSessions = await visibleSessions
            .Include(item => item.ProgrammeModule)
            .Include(item => item.AdminSessionReview)
            .OrderByDescending(item => item.StudentEvaluation != null && item.TutorEvaluation != null)
            .ThenByDescending(item => item.StudentEvaluation != null || item.TutorEvaluation != null)
            .ThenByDescending(item => item.ScheduledStartTime).ThenByDescending(item => item.BookingId)
            .Skip((SessionPage - 1) * SessionPageSize)
            .Take(SessionPageSize).ToListAsync(cancellationToken);
        return Page();
    }
}
