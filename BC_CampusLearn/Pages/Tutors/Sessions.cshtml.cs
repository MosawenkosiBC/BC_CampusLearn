using BC_CampusLearn.Authentication;
using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using BC_CampusLearn.Services.Sessions;
using BC_CampusLearn.Services.Teams;
using Microsoft.Extensions.Options;

namespace BC_CampusLearn.Pages.Tutors;

[Authorize]
public class SessionsModel : PageModel
{
    private static readonly TimeSpan SouthAfricaOffset =
        TimeSpan.FromHours(2);

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly ISessionLifecycleService _lifecycleService;
    private readonly TeamsMeetingOptions _teamsOptions;
    private readonly IBookingTeamsMeetingService? _teamsMeetings;

    public SessionsModel(
        ApplicationDbContext context,
        ICurrentUserService currentUserService,
        ISessionLifecycleService lifecycleService,
        IOptions<TeamsMeetingOptions>? teamsOptions = null,
        IBookingTeamsMeetingService? teamsMeetings = null)
    {
        _context = context;
        _currentUserService = currentUserService;
        _lifecycleService = lifecycleService;
        _teamsOptions = teamsOptions?.Value ?? new TeamsMeetingOptions();
        _teamsMeetings = teamsMeetings;
    }

    public bool TeamsMeetingCreationEnabled => _teamsOptions.Enabled;

    public async Task<IActionResult> OnPostGenerateTeamsLinkAsync(int bookingId, CancellationToken cancellationToken)
    {
        CurrentUser currentUser = _currentUserService.GetRequiredUser();
        int? tutorId = await _context.Tutors.AsNoTracking()
            .Where(tutor => tutor.BcUserId == currentUser.BcUserId &&
                tutor.Status == TutorStatus.Approved && tutor.IsActive)
            .Select(tutor => (int?)tutor.TutorId)
            .SingleOrDefaultAsync(cancellationToken);
        if (!tutorId.HasValue) return Forbid();
        SessionLifecycleResult result = _teamsMeetings is null
            ? SessionLifecycleResult.Failure("Teams meeting creation is not configured.")
            : await _teamsMeetings.CreateAsync(_currentUserService.GetRequiredUser().BcUserId, bookingId, cancellationToken);
        if (result.Succeeded)
            result = await _lifecycleService.ConfirmAsync(tutorId.Value,
                currentUser.BcUserId, bookingId, null, cancellationToken);
        string? link = result.Succeeded
            ? await _context.MeetingLinks.Where(item => item.BookingId == bookingId).Select(item => item.Url).SingleOrDefaultAsync(cancellationToken)
            : null;
        return new JsonResult(new { success = result.Succeeded, message = result.ErrorMessage, link });
    }

    [BindProperty(SupportsGet = true)]
    public string? StudentFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ModuleFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? DateFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? LocationFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public BookingStatus? StatusFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string SortBy { get; set; } = "date";

    [BindProperty(SupportsGet = true)]
    public string SortDirection { get; set; } = "desc";

    public IReadOnlyList<TutorSessionListItemViewModel> Sessions
    { get; private set; } = Array.Empty<TutorSessionListItemViewModel>();

    [TempData]
    public string? SuccessMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public IEnumerable<SelectListItem> StatusOptions =>
        Enum.GetValues<BookingStatus>()
            .Select(status => new SelectListItem(
                status.ToDisplayText(),
                status.ToString()));

    [BindProperty(SupportsGet = true)]
    public string? ReviewFilter { get; set; }

    public int PendingStudentReviewCount { get; private set; }
    public int PendingTutorReviewCount { get; private set; }

    public bool HasActiveFilters =>
        ReviewFilter is not null ||
        !string.IsNullOrWhiteSpace(StudentFilter) ||
        !string.IsNullOrWhiteSpace(ModuleFilter) ||
        DateFilter.HasValue ||
        !string.IsNullOrWhiteSpace(LocationFilter) ||
        StatusFilter.HasValue;

    public bool IsSortedBy(string column) =>
        string.Equals(
            SortBy,
            column,
            StringComparison.OrdinalIgnoreCase);

    public string GetNextSortDirection(string column) =>
        IsSortedBy(column) &&
        string.Equals(
            SortDirection,
            "asc",
            StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

    public IDictionary<string, string> GetRouteData(string column)
    {
        Dictionary<string, string> routeData = new()
        {
            ["SortBy"] = column,
            ["SortDirection"] = GetNextSortDirection(column)
        };

        AddRouteValue(routeData, "ReviewFilter", ReviewFilter);
        AddRouteValue(routeData, "StudentFilter", StudentFilter);
        AddRouteValue(routeData, "ModuleFilter", ModuleFilter);
        AddRouteValue(
            routeData,
            "DateFilter",
            DateFilter?.ToString("yyyy-MM-dd"));
        AddRouteValue(routeData, "LocationFilter", LocationFilter);
        AddRouteValue(
            routeData,
            "StatusFilter",
            StatusFilter?.ToString());

        return routeData;
    }

    public async Task<IActionResult> OnGetAsync(
        CancellationToken cancellationToken)
    {
        CurrentUser currentUser =
            _currentUserService.GetRequiredUser();
        int? tutorId = await _context.Tutors
            .AsNoTracking()
            .Where(tutor =>
                tutor.BcUserId == currentUser.BcUserId &&
                ((tutor.Status == TutorStatus.Approved && tutor.IsActive) ||
                 tutor.Status == TutorStatus.Deregistered))
            .Select(tutor => (int?)tutor.TutorId)
            .SingleOrDefaultAsync(cancellationToken);

        if (!tutorId.HasValue)
        {
            return Forbid();
        }

        await _lifecycleService.ProcessDueTransitionsAsync(cancellationToken);

        IQueryable<Booking> query = _context.Bookings
            .AsNoTracking()
            .Where(booking => booking.TutorId == tutorId.Value);

        ReviewFilter = ReviewFilter?.Trim().ToLowerInvariant();
        if (ReviewFilter is not ("student" or "tutor"))
        {
            ReviewFilter = null;
        }

        // Workload totals cover this tutor's completed sessions, before list filters.
        PendingStudentReviewCount = await query.CountAsync(booking =>
            booking.Status == BookingStatus.Completed &&
            booking.StudentEvaluation == null, cancellationToken);
        PendingTutorReviewCount = await query.CountAsync(booking =>
            booking.Status == BookingStatus.Completed &&
            booking.TutorEvaluation == null, cancellationToken);

        if (ReviewFilter == "student")
        {
            query = query.Where(booking =>
                booking.Status == BookingStatus.Completed &&
                booking.StudentEvaluation == null);
        }
        else if (ReviewFilter == "tutor")
        {
            query = query.Where(booking =>
                booking.Status == BookingStatus.Completed &&
                booking.TutorEvaluation == null);
        }

        if (!string.IsNullOrWhiteSpace(StudentFilter))
        {
            string studentFilter = StudentFilter.Trim();
            query = query.Where(booking =>
                booking.StudentName.Contains(studentFilter));
        }

        if (!string.IsNullOrWhiteSpace(ModuleFilter))
        {
            string moduleFilter = ModuleFilter.Trim();
            query = query.Where(booking =>
                booking.ProgrammeModule.ModuleCode.Contains(moduleFilter) ||
                booking.ProgrammeModule.ModuleName.Contains(moduleFilter));
        }

        if (DateFilter.HasValue)
        {
            DateTime localDate = DateFilter.Value.ToDateTime(
                TimeOnly.MinValue,
                DateTimeKind.Unspecified);
            DateTimeOffset dateStart = new(
                localDate,
                SouthAfricaOffset);
            DateTimeOffset dateEnd = dateStart.AddDays(1);

            query = query.Where(booking =>
                booking.ScheduledStartTime >= dateStart &&
                booking.ScheduledStartTime < dateEnd);
        }

        if (!string.IsNullOrWhiteSpace(LocationFilter))
        {
            string locationFilter = LocationFilter.Trim();
            query = query.Where(booking =>
                booking.Location.Contains(locationFilter));
        }

        if (StatusFilter.HasValue)
        {
            query = query.Where(booking =>
                booking.Status == StatusFilter.Value);
        }

        List<TutorSessionListItemViewModel> sessions = await query
            .Select(booking => new TutorSessionListItemViewModel
            {
                BookingId = booking.BookingId,
                StudentName = booking.StudentName,
                ModuleCode = booking.ProgrammeModule.ModuleCode,
                ModuleName = booking.ProgrammeModule.ModuleName,
                Location = booking.Location,
                ScheduledStartTime = booking.ScheduledStartTime,
                Duration = booking.Duration,
                Status = booking.Status,
                TutorReviewSubmitted = booking.TutorEvaluation != null,
                MeetingLinkUrl = booking.MeetingLink == null ? null : booking.MeetingLink.Url,
                HasGeneratedTeamsLink = booking.MeetingLink != null && booking.MeetingLink.TeamsEventId != null && !booking.MeetingLink.TeamsManualFallbackAllowed
            })
            .ToListAsync(cancellationToken);

        bool descending = string.Equals(
            SortDirection,
            "desc",
            StringComparison.OrdinalIgnoreCase);

        sessions = SortBy.Trim().ToLowerInvariant() switch
        {
            "student" => descending
                ? sessions.OrderByDescending(session => session.StudentName)
                    .ToList()
                : sessions.OrderBy(session => session.StudentName).ToList(),
            "module" => descending
                ? sessions.OrderByDescending(session => session.ModuleCode)
                    .ToList()
                : sessions.OrderBy(session => session.ModuleCode).ToList(),
            "location" => descending
                ? sessions.OrderByDescending(session => session.Location)
                    .ToList()
                : sessions.OrderBy(session => session.Location).ToList(),
            "status" => descending
                ? sessions.OrderByDescending(session => session.Status)
                    .ToList()
                : sessions.OrderBy(session => session.Status).ToList(),
            _ => descending
                ? sessions.OrderByDescending(
                    session => session.ScheduledStartTime).ToList()
                : sessions.OrderBy(
                    session => session.ScheduledStartTime).ToList()
        };

        Sessions = sessions;
        return Page();
    }

    public async Task<IActionResult> OnPostConfirmAsync(
        int bookingId,
        string? meetingLink,
        CancellationToken cancellationToken)
    {
        CurrentUser currentUser = _currentUserService.GetRequiredUser();
        int? tutorId = await _context.Tutors
            .AsNoTracking()
            .Where(tutor =>
                tutor.BcUserId == currentUser.BcUserId &&
                tutor.Status == TutorStatus.Approved &&
                tutor.IsActive)
            .Select(tutor => (int?)tutor.TutorId)
            .SingleOrDefaultAsync(cancellationToken);

        if (!tutorId.HasValue)
        {
            return Forbid();
        }

        SessionLifecycleResult result = string.IsNullOrWhiteSpace(meetingLink)
            ? SessionLifecycleResult.Failure("Enter a meeting link to confirm the session.")
            : await _lifecycleService.ConfirmAsync(
            tutorId.Value,
            currentUser.BcUserId,
            bookingId,
            meetingLink,
            cancellationToken);

        if (result.Succeeded)
        {
            SuccessMessage = "Session confirmed and meeting link saved.";
        }
        else
        {
            ErrorMessage = result.ErrorMessage;
        }

        if (Request.Headers.Accept.Any(value => value?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true))
            return new JsonResult(new { success = result.Succeeded, message = result.ErrorMessage });

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeclineAsync(
        int bookingId,
        string? declineReasonOption,
        string? customDeclineReason,
        CancellationToken cancellationToken)
    {
        CurrentUser currentUser = _currentUserService.GetRequiredUser();
        int? tutorId = await _context.Tutors
            .AsNoTracking()
            .Where(tutor =>
                tutor.BcUserId == currentUser.BcUserId &&
                tutor.Status == TutorStatus.Approved &&
                tutor.IsActive)
            .Select(tutor => (int?)tutor.TutorId)
            .SingleOrDefaultAsync(cancellationToken);

        if (!tutorId.HasValue)
        {
            return Forbid();
        }

        string? declineReason = declineReasonOption switch
        {
            "schedule-conflict" => "Schedule conflict.",
            "unable-to-accommodate" =>
                "Unable to accommodate the requested session.",
            "other" when !string.IsNullOrWhiteSpace(customDeclineReason) =>
                customDeclineReason.Trim(),
            "none" => null,
            _ => string.Empty
        };

        if (declineReason == string.Empty ||
            declineReason?.Length > 1000)
        {
            ErrorMessage = declineReasonOption == "other"
                ? "Enter a custom decline reason of up to 1000 characters."
                : "Choose a valid decline reason.";
            return RedirectToPage();
        }

        SessionLifecycleResult result =
            await _lifecycleService.DeclineAsync(
                tutorId.Value,
                currentUser.BcUserId,
                bookingId,
                declineReason,
                reopenAvailability: false,
                cancellationToken);

        if (result.Succeeded)
        {
            SuccessMessage = $"Booking declined. {result.WarningMessage}".Trim();
        }
        else
        {
            ErrorMessage = result.ErrorMessage;
        }

        return RedirectToPage();
    }

    private static void AddRouteValue(
        IDictionary<string, string> routeData,
        string key,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            routeData[key] = value;
        }
    }
}
