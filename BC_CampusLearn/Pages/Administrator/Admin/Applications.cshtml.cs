using BC_CampusLearn.Authentication;
using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Models.ViewModels;
using BC_CampusLearn.Services.Notifications;
using BC_CampusLearn.Services.Applications;
using BC_CampusLearn.Services.Tutors;
using BC_CampusLearn.Services.Students;
using BC_CampusLearn.Services.Teams;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace BC_CampusLearn.Pages.Administrator.Admin;

[Authorize(Roles = nameof(BcUserRole.Admin) + "," + nameof(BcUserRole.SuperAdmin))]
public class ApplicationsModel : ManualTutorPageModel
{
    public override bool CanAddTutor => _currentUserService is null ||
        (_currentUserService.IsAuthenticated &&
         _currentUserService.GetRequiredUser().Role is BcUserRole.Admin or BcUserRole.SuperAdmin);

    protected override IActionResult RedirectAfterAddTutor() =>
        RedirectToPage(new { Stage = "placement" });

    private static readonly string[] ValidStages = { "applications", "shortlist", "interview", "placement" };
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService? _currentUserService;
    private readonly ITutorApplicationEmailSender? _emailSender;
    private readonly IWebHostEnvironment? _environment;
    private readonly InterviewTeamsMeetingService? _interviewMeetings;

    public ApplicationsModel(
        ApplicationDbContext context,
        ICurrentUserService? currentUserService = null,
        ITutorApplicationEmailSender? emailSender = null,
        IStudentDetailsService? studentDetailsService = null,
        IWebHostEnvironment? environment = null,
        InterviewTeamsMeetingService? interviewMeetings = null) : base(
            context, studentDetailsService, currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _emailSender = emailSender;
        _environment = environment;
        _interviewMeetings = interviewMeetings;
    }

    [BindProperty(SupportsGet = true)]
    public string Stage { get; set; } = "applications";

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string Sort { get; set; } = "average";

    [BindProperty(SupportsGet = true)]
    public string SortDirection { get; set; } = "desc";

    public bool OpenApplications { get; private set; }
    public bool SeniorTutorApplicationsOpen { get; private set; }
    public int? ShortlistLimit { get; private set; }
    public DateTime? ApplicationOpenDate { get; private set; }
    public DateTime? ApplicationCloseDate { get; private set; }
    public DateTime? SeniorTutorApplicationOpenDate { get; private set; }
    public DateTime? SeniorTutorApplicationCloseDate { get; private set; }
    public int ApplicationCount { get; private set; }
    public int RemainingApplicationCount { get; private set; }
    public int ShortlistCount { get; private set; }
    public int InterviewCount { get; private set; }
    public int PlacementCount { get; private set; }

    [TempData]
    public bool ShowReviewResultModal { get; set; }

    [TempData]
    public bool ShowShortlistThresholdModal { get; set; }

    [TempData]
    public bool ShowApplicationSettingsModal { get; set; }

    [TempData]
    public int? OpenShortlistCandidateId { get; set; }

    [TempData]
    public int? OpenInterviewRoomCandidateId { get; set; }

    [TempData]
    public string? InterviewRoomMessage { get; set; }

    public IReadOnlyList<ApplicationCandidate> Candidates { get; private set; }
        = Array.Empty<ApplicationCandidate>();
    [BindProperty]
    public InterviewPreparationInput InterviewPreparation { get; set; } = new();

    [BindProperty]
    public ApplicationMessageInput Communication { get; set; } = new();

    [BindProperty]
    public ApplicationMessageInput RejectionMessage { get; set; } = new();

    [BindProperty]
    [StringLength(4000, ErrorMessage = "Interview notes cannot exceed 4,000 characters.")]
    public string? InterviewNotes { get; set; }

    [BindProperty]
    public InterviewMeetingInput Meeting { get; set; } = new();
    public CurrentUser? SchedulingAdmin { get; private set; }
    public IReadOnlyList<InterviewPanelInput> PanelDirectory { get; private set; } = [];
    public Dictionary<int, TutorInterviewMeeting> InterviewMeetings { get; private set; } = [];
    public int? FailedMeetingTutorId { get; private set; }
    public string? MeetingError { get; private set; }
    public int? OpenInterviewEditCandidateId { get; private set; }

    public string? GetInterviewMeetingLink(ApplicationCandidate candidate)
    {
        if (InterviewMeetings.TryGetValue(candidate.TutorId, out var meeting) &&
            meeting.CancelledAt is null &&
            Uri.TryCreate(meeting.JoinUrl?.Trim(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            return meeting.JoinUrl!.Trim();
        }
        return candidate.HasInterviewMeetingLink ? candidate.InterviewLocation!.Trim() : null;
    }

    public InterviewMeetingInput GetMeetingInput(ApplicationCandidate candidate)
    {
        if (InterviewMeetings.TryGetValue(candidate.TutorId, out var saved))
        {
            if (FailedMeetingTutorId == candidate.TutorId && saved.CompletedAt is not null) return Meeting;
            return InterviewMeetingInput.FromRequest(JsonSerializer.Deserialize<TeamsCalendarRequest>(saved.RequestJson)!);
        }
        if (FailedMeetingTutorId == candidate.TutorId) return Meeting;
        return new InterviewMeetingInput
        {
            Title = $"Peer Tutoring Programme Interview : {candidate.DisplayName}",
            Message = "Please join us for your tutor interview. We look forward to meeting you.",
            Panel = InterviewMeetingInput.IsEmail(SchedulingAdmin?.Email) &&
                PanelDirectory.Any(p => string.Equals(p.Email, SchedulingAdmin.Email, StringComparison.OrdinalIgnoreCase))
                ? [new InterviewPanelInput { Email = SchedulingAdmin!.Email, Name = SchedulingAdmin.DisplayName }]
                : []
        };
    }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        NormalizeStage();
        Sort = Sort is "average" or "programme" or "year" or "modules"
            ? Sort : "average";
        SortDirection = SortDirection == "asc" ? "asc" : "desc";
        await TutorApplicationReview
            .RemoveRejectedApplicationsWhenCycleClosedAsync(
                _context,
                cancellationToken);
        await LoadSettingsAsync(cancellationToken);

        IQueryable<Tutor> applications = _context.Tutors
            .AsNoTracking()
            .Where(tutor =>
                (tutor.Status == TutorStatus.Pending ||
                    (tutor.Status == TutorStatus.Approved && tutor.IsActive)) &&
                tutor.ApplicationStage != TutorApplicationStage.Rejected);
        string? normalizedSearch = Search?.Trim();
        RemainingApplicationCount = await applications.CountAsync(tutor =>
            tutor.Status == TutorStatus.Pending &&
            tutor.ApplicationStage == TutorApplicationStage.Submitted,
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            applications = applications.Where(tutor =>
                tutor.BcUser.DisplayName.Contains(normalizedSearch) ||
                tutor.BcUser.PersonnelNumber.Contains(normalizedSearch) ||
                tutor.Programme.Name.Contains(normalizedSearch));
        }

        ApplicationCount = await applications.CountAsync(tutor =>
            tutor.Status == TutorStatus.Pending &&
            tutor.ApplicationStage == TutorApplicationStage.Submitted,
            cancellationToken);
        ShortlistCount = await applications.CountAsync(tutor =>
            tutor.Status == TutorStatus.Pending &&
            tutor.ApplicationStage == TutorApplicationStage.Shortlisted,
            cancellationToken);
        InterviewCount = await applications.CountAsync(tutor =>
            tutor.Status == TutorStatus.Pending &&
            tutor.ApplicationStage == TutorApplicationStage.Interview,
            cancellationToken);
        PlacementCount = await applications.CountAsync(tutor =>
            tutor.Status == TutorStatus.Approved ||
            tutor.ApplicationStage == TutorApplicationStage.Placement,
            cancellationToken);

        IQueryable<Tutor> candidates = Stage switch
        {
            "shortlist" => applications.Where(tutor =>
                tutor.Status == TutorStatus.Pending &&
                tutor.ApplicationStage == TutorApplicationStage.Shortlisted),
            "interview" => applications.Where(tutor =>
                tutor.Status == TutorStatus.Pending &&
                tutor.ApplicationStage == TutorApplicationStage.Interview),
            "placement" => applications.Where(tutor =>
                tutor.Status == TutorStatus.Approved ||
                tutor.ApplicationStage == TutorApplicationStage.Placement),
            _ => applications.Where(tutor =>
                tutor.Status == TutorStatus.Pending &&
                tutor.ApplicationStage == TutorApplicationStage.Submitted)
        };

        var orderedCandidates = (Sort, SortDirection) switch
        {
            ("programme", "asc") => candidates.OrderBy(tutor => tutor.Programme.Name),
            ("programme", _) => candidates.OrderByDescending(tutor => tutor.Programme.Name),
            ("year", "asc") => candidates.OrderBy(tutor => tutor.YearOfStudy),
            ("year", _) => candidates.OrderByDescending(tutor => tutor.YearOfStudy),
            ("modules", "asc") => candidates.OrderBy(tutor => tutor.TutorCourseModules.Count(item => tutor.IsReapplication ? item.IsReapplicationSelection : item.IsActive)),
            ("modules", _) => candidates.OrderByDescending(tutor => tutor.TutorCourseModules.Count(item => tutor.IsReapplication ? item.IsReapplicationSelection : item.IsActive)),
            ("average", "asc") => candidates.OrderBy(tutor => tutor.OverallAverage),
            _ => candidates.OrderByDescending(tutor => tutor.OverallAverage)
        };

        Candidates = await orderedCandidates
            .ThenByDescending(tutor => tutor.OverallAverage)
            .ThenByDescending(tutor => tutor.SubmittedAt)
            .ThenBy(tutor => tutor.TutorId)
            .Select(tutor => new ApplicationCandidate
            {
                TutorId = tutor.TutorId,
                DisplayName = string.IsNullOrWhiteSpace(tutor.BcUser.DisplayName)
                    ? tutor.BcUser.PersonnelNumber
                    : tutor.BcUser.DisplayName,
                PersonnelNumber = tutor.BcUser.PersonnelNumber,
                ProgrammeName = tutor.Programme.Name,
                YearOfStudy = tutor.YearOfStudy,
                OverallAverage = tutor.OverallAverage,
                ModuleCount = tutor.TutorCourseModules.Count(item => tutor.IsReapplication ? item.IsReapplicationSelection : item.IsActive),
                SubmittedAt = tutor.SubmittedAt,
                Status = tutor.Status,
                ApplicationStage = tutor.Status == TutorStatus.Approved
                    ? TutorApplicationStage.Placement
                    : tutor.ApplicationStage,
                Email = tutor.BcUser.Email,
                PhoneNumber = tutor.PhoneNumber,
                CampusOfStudy = tutor.CampusOfStudy,
                PreferredTutoringMode = tutor.PreferredTutoringMode,
                ReasonForTutoring = tutor.ReasonForTutoring,
                TeachingStyle = tutor.TeachingStyle,
                PreviousTutoringExperience = tutor.PreviousTutoringExperience,
                DemonstrationVideoUrl = tutor.DemonstrationVideoUrl,
                InterviewPreparationNotes = tutor.InterviewPreparationNotes,
                InterviewNotes = tutor.InterviewNotes,
                InterviewScheduledAt = tutor.InterviewScheduledAt,
                InterviewDurationMinutes = tutor.InterviewDurationMinutes,
                InterviewLocation = tutor.InterviewLocation,
                DecisionHistory = tutor.ApplicationReviewDecisions
                    .OrderByDescending(decision => decision.ReviewedAt)
                    .Select(decision => new CandidateDecision
                    {
                        PreviousStage = decision.PreviousStage,
                        NewStage = decision.NewStage,
                        Notes = decision.Reason,
                        AdminName = decision.AdminName,
                        ReviewedAt = decision.ReviewedAt
                    })
                    .ToList(),
                Modules = tutor.TutorCourseModules
                    .Where(item => tutor.IsReapplication ? item.IsReapplicationSelection : item.IsActive)
                    .OrderBy(item => item.ProgrammeModule.ModuleCode)
                    .Select(item => new CandidateModule
                    {
                        Code = item.ProgrammeModule.ModuleCode,
                        Name = item.ProgrammeModule.ModuleName
                    })
                    .ToList(),
                Documents = tutor.TutorDocuments
                    .Where(document => !document.IsArchived)
                    .OrderBy(document => document.DocumentType)
                    .Select(document => new CandidateDocument
                    {
                        TutorDocumentId = document.TutorDocumentId,
                        DocumentType = document.DocumentType,
                        OriginalFileName = document.OriginalFileName
                    })
                    .ToList()
            })
            .ToListAsync(cancellationToken);

        if (Stage is "shortlist" or "interview")
        {
            SchedulingAdmin = _currentUserService?.GetRequiredUser();
            PanelDirectory = await _context.BcUsers.AsNoTracking()
                .Where(u => u.IsAdministrativeAccessActive && u.Email != null &&
                    (u.Role == BcUserRole.Admin || u.Role == BcUserRole.SuperAdmin))
                .OrderBy(u => u.DisplayName)
                .Select(u => new InterviewPanelInput { Email = u.Email, Name = u.DisplayName }).ToListAsync(cancellationToken);
            int[] ids = Candidates.Select(c => c.TutorId).ToArray();
            var meetings = await _context.TutorInterviewMeetings.AsNoTracking().Where(m => ids.Contains(m.TutorId)).ToListAsync(cancellationToken);
            InterviewMeetings = meetings.Where(m => Candidates.Any(c => c.TutorId == m.TutorId && c.SubmittedAt == m.ApplicationSubmittedAt))
                .ToDictionary(m => m.TutorId);
        }

        if (Stage == "placement")
        {
            await LoadManualTutorOptionsAsync(cancellationToken);
        }
    }

    public async Task<IActionResult> OnGetExportAsync(
        CancellationToken cancellationToken)
    {
        NormalizeStage();
        if (Stage is not ("shortlist" or "interview"))
        {
            return BadRequest();
        }

        await OnGetAsync(cancellationToken);
        var rows = Candidates.Select(candidate => new TutorApplicationExportRow(
            candidate.DisplayName,
            candidate.ProgrammeName,
            candidate.OverallAverage,
            candidate.YearOfStudy,
            string.Join(", ", candidate.Modules.Select(module => module.Code)),
            null,
            Stage == "interview"
                ? candidate.InterviewNotes
                : candidate.InterviewPreparationNotes)).ToList();
        string fileName = $"tutor-applications-{Stage}-{DateTime.UtcNow:yyyy-MM-dd}.xlsx";
        return File(
            ApplicationWorkbook.CreateTutorApplications(Stage, rows),
            ApplicationWorkbook.ContentType,
            fileName);
    }

    public async Task<IActionResult> OnPostRejectSelectedAsync(
        int[]? selectedTutorIds,
        bool confirmRejectSelected,
        CancellationToken cancellationToken)
    {
        if (!confirmRejectSelected)
            PageError = "Confirm that you want to reject the selected applicants and permanently delete their tutor profiles and documents.";
        else
        {
            ShortlistResult result = await TutorApplicationReview.RejectSelectedAsync(
                _context, selectedTutorIds ?? Array.Empty<int>(), cancellationToken,
                _currentUserService?.GetRequiredUser().BcUserId, _environment?.ContentRootPath);
            if (result.Succeeded)
                PageMessage = result.Message;
            else
                PageError = result.Message;
        }
        return RedirectToPage(new { Stage = "applications", Search, Sort, SortDirection });
    }

    public async Task<IActionResult> OnPostRejectRemainingAsync(
        bool confirmRejectRemaining,
        CancellationToken cancellationToken)
    {
        if (!confirmRejectRemaining)
        {
            PageError = "Confirm that you want to reject all remaining applications and permanently delete their tutor profiles and documents.";
        }
        else
        {
            ShortlistResult result = await TutorApplicationReview.RejectRemainingAsync(
                _context, cancellationToken,
                _currentUserService?.GetRequiredUser().BcUserId,
                _environment?.ContentRootPath);
            if (result.Succeeded)
                PageMessage = result.Message;
            else
                PageError = result.Message;
        }
        return RedirectToPage(new { Stage = "applications", Search, Sort, SortDirection });
    }

    public async Task<IActionResult> OnPostSettingsAsync(
        bool isOpen,
        bool seniorTutorApplicationsOpen,
        int? shortlistLimit,
        DateTime? openDate,
        DateTime? closeDate,
        DateTime? seniorOpenDate,
        DateTime? seniorCloseDate,
        CancellationToken cancellationToken)
    {
        TutorApplicationSettings? settings = await _context
            .TutorApplicationSettings.SingleOrDefaultAsync(cancellationToken);
        bool applicationsWereOpen = settings?.IsOpen ?? false;
        bool seniorTutorApplicationsWereOpen =
            settings?.SeniorTutorApplicationsOpen ?? false;

        if (settings is null)
        {
            settings = new TutorApplicationSettings();
            _context.TutorApplicationSettings.Add(settings);
        }

        if (isOpen && ((shortlistLimit.HasValue && shortlistLimit.Value < 1) ||
            !openDate.HasValue || !closeDate.HasValue ||
            openDate.Value.Date > closeDate.Value.Date ||
            closeDate.Value.Date < DateTime.UtcNow.Date))
        {
            PageError = "Enter valid opening and closing dates. The shortlist target is optional.";
            ShowApplicationSettingsModal = true;
            return RedirectToPage(new { Stage, Search });
        }

        if (seniorTutorApplicationsOpen &&
            (!seniorOpenDate.HasValue || !seniorCloseDate.HasValue ||
             seniorOpenDate.Value.Date > seniorCloseDate.Value.Date ||
             seniorCloseDate.Value.Date < DateTime.UtcNow.Date))
        {
            PageError = "Enter valid Senior Tutor and Head of Tutor application opening and closing dates.";
            ShowApplicationSettingsModal = true;
            return RedirectToPage(new { Stage, Search });
        }

        settings.IsOpen = isOpen;
        settings.SeniorTutorApplicationsOpen = seniorTutorApplicationsOpen;
        if (isOpen)
        {
            if (!applicationsWereOpen)
            {
                settings.TutorApplicationsNotificationSentAt = null;
            }
            settings.ShortlistLimit = shortlistLimit;
            settings.OpenDate = openDate!.Value.Date;
            settings.CloseDate = closeDate!.Value.Date;
            settings.ContinueAfterShortlistLimit = false;
        }
        if (seniorTutorApplicationsOpen)
        {
            if (!seniorTutorApplicationsWereOpen)
            {
                settings.SeniorTutorApplicationsNotificationSentAt = null;
            }
            settings.SeniorTutorOpenDate = seniorOpenDate!.Value.Date;
            settings.SeniorTutorCloseDate = seniorCloseDate!.Value.Date;
        }
        settings.NotifyStudents = isOpen;
        settings.UpdatedAt = DateTime.UtcNow;

        await TutorApplicationNotificationDispatcher.AddDueNotificationsAsync(
            _context,
            settings,
            DateTimeOffset.UtcNow,
            cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        if (!settings.IsAcceptingApplications(DateTime.UtcNow))
        {
            await TutorApplicationReview
                .RemoveRejectedApplicationsWhenCycleClosedAsync(
                    _context,
                    cancellationToken);
        }

        PageMessage = "Application availability was updated.";
        return RedirectToPage(new
        {
            Stage = isOpen ? Stage : "applications",
            Search
        });
    }

    public async Task<IActionResult> OnPostContinueShortlistingAsync(
        CancellationToken cancellationToken)
    {
        TutorApplicationSettings? settings = await _context
            .TutorApplicationSettings.SingleOrDefaultAsync(cancellationToken);
        if (settings is null || !settings.ShortlistLimit.HasValue)
        {
            PageError = "The application cycle settings could not be found.";
            return RedirectToPage(new { Stage = "applications", Search });
        }

        settings.ContinueAfterShortlistLimit = true;
        settings.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        PageMessage = "You can continue adding candidates beyond the shortlist target.";
        return RedirectToPage(new { Stage = "applications", Search });
    }

    public async Task<IActionResult> OnPostShortlistAsync(
        int tutorId,
        string? reviewReason,
        CancellationToken cancellationToken)
    {
        ShortlistResult result = await TutorApplicationReview.ShortlistAsync(
            _context,
            tutorId,
            reviewReason,
            cancellationToken,
            _currentUserService?.GetRequiredUser().BcUserId);
        if (!result.Succeeded)
        {
            PageError = result.Message;
            ShowShortlistThresholdModal = result.RequiresContinuation;
            return RedirectToPage(new { Stage = "applications", Search });
        }

        PageMessage = result.Message;
        ShowShortlistThresholdModal = result.ShortlistLimitReached;
        return RedirectToPage(new { Stage = "applications", Search });
    }

    public async Task<IActionResult> OnPostMoveToInterviewAsync(
        int tutorId,
        CancellationToken cancellationToken)
    {
        // Keep the former endpoint, but require the same Teams scheduling flow.
        return await OnPostScheduleInterviewAsync(tutorId, cancellationToken);
    }

    public async Task<IActionResult> OnPostScheduleInterviewAsync(int tutorId, CancellationToken cancellationToken)
    {
        var user = _currentUserService?.GetRequiredUser();
        var result = user is null || _interviewMeetings is null
            ? ShortlistResult.Failure("Interview scheduling is unavailable. Sign in as an administrator and retry.")
            : !ModelState.IsValid && ModelState.Any(x => x.Key.StartsWith("Meeting.") && x.Value!.Errors.Count > 0)
                ? ShortlistResult.Failure("Check the interview fields and try again.")
                : await _interviewMeetings.CreateAsync(tutorId, user.BcUserId, Meeting, cancellationToken);
        if (result.Succeeded)
        {
            PageMessage = "Interview scheduled. The candidate and selected panel have been invited through Mzala Connect.";
            return RedirectToPage(new { Stage = "interview", Search });
        }
        // Render the same modal with the entered form. Never redirect away and lose it.
        _context.ChangeTracker.Clear();
        FailedMeetingTutorId = tutorId;
        MeetingError = result.Message;
        OpenShortlistCandidateId = tutorId;
        Stage = "shortlist";
        await OnGetAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostUpdateInterviewAsync(int tutorId, CancellationToken cancellationToken)
    {
        var user = _currentUserService?.GetRequiredUser();
        var result = user is null || _interviewMeetings is null
            ? ShortlistResult.Failure("Interview scheduling is unavailable. Sign in as an administrator and retry.")
            : ModelState.Any(x => x.Key.StartsWith("Meeting.") && x.Value!.Errors.Count > 0)
                ? ShortlistResult.Failure("Check the interview fields and try again.")
                : await _interviewMeetings.UpdateAsync(tutorId, user.BcUserId, Meeting, cancellationToken);
        if (result.Succeeded)
        {
            PageMessage = result.Message;
            return RedirectToPage(new { Stage = "interview", Search });
        }
        _context.ChangeTracker.Clear();
        FailedMeetingTutorId = tutorId;
        MeetingError = result.Message;
        OpenInterviewEditCandidateId = tutorId;
        Stage = "interview";
        await OnGetAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostSendCommunicationAsync(
        int tutorId,
        CancellationToken cancellationToken)
    {
        string? validationError = ValidateComposedMessage(
            Communication,
            requireNotificationMessage: false);
        if (validationError is not null)
        {
            PageError = validationError;
            return RedirectToPage(new { Stage, Search });
        }

        var recipient = await GetCommunicationRecipientAsync(
            tutorId,
            cancellationToken);
        if (recipient is null || string.IsNullOrWhiteSpace(recipient.Email))
        {
            PageError = "The candidate does not have an email address.";
            return RedirectToPage(new { Stage, Search });
        }

        _context.UserNotifications.Add(new UserNotification
        {
            RecipientBcUserId = recipient.BcUserId,
            Title = "Tutor application communication sent",
            Message = $"The Mzala Connect Tutor Team sent you an email about your tutor application. Please check {recipient.Email} for the full message.",
            LinkUrl = "/Tutors/TutorApplication",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await _context.SaveChangesAsync(cancellationToken);

        if (_emailSender is not null)
        {
            await _emailSender.SendComposedAsync(
                recipient.Email,
                Communication.Subject.Trim(),
                Communication.EmailBody.Trim(),
                cancellationToken);
        }

        PageMessage = "The communication was sent to the candidate.";
        return RedirectToPage(new { Stage, Search });
    }

    public async Task<IActionResult> OnPostSaveInterviewPreparationAsync(
        int tutorId,
        CancellationToken cancellationToken)
    {
        ShortlistResult result = await TutorApplicationReview
            .SaveInterviewPreparationAsync(
                _context,
                tutorId,
                InterviewPreparation.ToDetails(),
                cancellationToken,
                _currentUserService?.GetRequiredUser().BcUserId);

        OpenShortlistCandidateId = tutorId;
        if (result.Succeeded)
        {
            PageMessage = result.Message;
        }
        else
        {
            PageError = result.Message;
        }

        return RedirectToPage(new { Stage = "shortlist", Search });
    }

    public async Task<IActionResult> OnPostRejectShortlistedAsync(
        int tutorId,
        CancellationToken cancellationToken)
    {
        string? validationError = ValidateNotificationMessage(
            RejectionMessage.NotificationMessage);
        if (validationError is not null)
        {
            PageError = validationError;
            return RedirectToPage(new { Stage = "shortlist", Search });
        }

        ShortlistResult result = await TutorApplicationReview.RejectShortlistedAsync(
            _context,
            tutorId,
            InterviewPreparation.Notes,
            cancellationToken,
            _currentUserService?.GetRequiredUser().BcUserId,
            RejectionMessage.NotificationMessage);

        if (result.Succeeded)
        {
            PageMessage = result.Message;
        }
        else
        {
            PageError = result.Message;
        }

        return RedirectToPage(new { Stage = "shortlist", Search });
    }

    public async Task<IActionResult> OnPostSaveInterviewNotesAsync(
        int tutorId,
        CancellationToken cancellationToken)
    {
        OpenInterviewRoomCandidateId = tutorId;
        string normalizedNotes = InterviewNotes?.Trim() ?? string.Empty;

        if (normalizedNotes.Length > 4000)
        {
            PageError = "Interview notes cannot exceed 4,000 characters.";
            return RedirectToPage(new { Stage = "interview", Search });
        }

        Tutor? candidate = await _context.Tutors.SingleOrDefaultAsync(
            tutor => tutor.TutorId == tutorId &&
                tutor.Status == TutorStatus.Pending &&
                tutor.ApplicationStage == TutorApplicationStage.Interview,
            cancellationToken);

        if (candidate is null)
        {
            PageError = "This candidate is no longer in the interview stage.";
            return RedirectToPage(new { Stage = "interview", Search });
        }

        candidate.InterviewNotes = string.IsNullOrWhiteSpace(normalizedNotes)
            ? null
            : normalizedNotes;
        await _context.SaveChangesAsync(cancellationToken);
        InterviewRoomMessage = "Interview notes saved.";

        return RedirectToPage(new { Stage = "interview", Search });
    }

    public async Task<IActionResult> OnPostMoveToPlacementAsync(
        int tutorId,
        CancellationToken cancellationToken)
    {
        ShortlistResult result = await TutorApplicationReview
            .MoveInterviewToPlacementAsync(
                _context,
                tutorId,
                cancellationToken,
                _currentUserService?.GetRequiredUser().BcUserId);

        if (result.Succeeded)
        {
            PageMessage = result.Message;
        }
        else
        {
            PageError = result.Message;
        }

        return RedirectToPage(new { Stage = "interview", Search });
    }

    public async Task<IActionResult> OnPostRejectInterviewedAsync(
        int tutorId,
        CancellationToken cancellationToken)
    {
        string? validationError = ValidateNotificationMessage(
            RejectionMessage.NotificationMessage);
        if (validationError is not null)
        {
            PageError = validationError;
            return RedirectToPage(new { Stage = "interview", Search });
        }

        ShortlistResult result = await TutorApplicationReview
            .RejectInterviewedAsync(
                _context,
                tutorId,
                null,
                cancellationToken,
                _currentUserService?.GetRequiredUser().BcUserId,
                RejectionMessage.NotificationMessage);

        if (result.Succeeded)
        {
            PageMessage = result.Message;
        }
        else
        {
            PageError = result.Message;
        }

        return RedirectToPage(new { Stage = "interview", Search });
    }

    private async Task<CommunicationRecipient?>
        GetCommunicationRecipientAsync(
            int tutorId,
            CancellationToken cancellationToken) =>
        await _context.Tutors
            .AsNoTracking()
            .Where(tutor => tutor.TutorId == tutorId)
            .Select(tutor => new CommunicationRecipient(
                tutor.BcUserId,
                tutor.BcUser.Email,
                string.IsNullOrWhiteSpace(tutor.BcUser.DisplayName)
                    ? tutor.BcUser.PersonnelNumber
                    : tutor.BcUser.DisplayName))
            .SingleOrDefaultAsync(cancellationToken);

    private static string? ValidateComposedMessage(
        ApplicationMessageInput message,
        bool requireNotificationMessage)
    {
        string subject = message.Subject?.Trim() ?? string.Empty;
        string body = message.EmailBody?.Trim() ?? string.Empty;
        string notification = message.NotificationMessage?.Trim() ??
            string.Empty;

        if (subject.Length is < 1 or > 200)
        {
            return "Enter an email subject of no more than 200 characters.";
        }

        if (body.Length is < 1 or > 5000)
        {
            return "Enter an email message of no more than 5,000 characters.";
        }

        if (requireNotificationMessage &&
            (notification.Length is < 1 or > 1000))
        {
            return "Enter a notification message of no more than 1,000 characters.";
        }

        return null;
    }

    private static string? ValidateNotificationMessage(string? message)
    {
        string notification = message?.Trim() ?? string.Empty;
        return notification.Length is < 1 or > 1000
            ? "Enter a notification message of no more than 1,000 characters."
            : null;
    }

    private sealed record CommunicationRecipient(
        int BcUserId,
        string? Email,
        string DisplayName);

    private async Task LoadSettingsAsync(CancellationToken cancellationToken)
    {
        TutorApplicationSettings? settings = await _context
            .TutorApplicationSettings
            .SingleOrDefaultAsync(cancellationToken);
        if (settings?.CloseExpiredApplications(DateTime.UtcNow) == true)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        OpenApplications = settings?.IsOpen ?? false;
        SeniorTutorApplicationsOpen =
            settings?.SeniorTutorApplicationsOpen ?? false;
        ShortlistLimit = settings?.ShortlistLimit;
        ApplicationOpenDate = settings?.OpenDate;
        ApplicationCloseDate = settings?.CloseDate;
        SeniorTutorApplicationOpenDate = settings?.SeniorTutorOpenDate;
        SeniorTutorApplicationCloseDate = settings?.SeniorTutorCloseDate;
    }

    private void NormalizeStage()
    {
        Stage = Stage?.Trim().ToLowerInvariant() ?? "applications";
        if (!ValidStages.Contains(Stage, StringComparer.Ordinal))
        {
            Stage = "applications";
        }
    }

    public static string GetDocumentTypeLabel(TutorDocumentType type) =>
        type switch
        {
            TutorDocumentType.AcademicTranscript => "Academic transcript",
            TutorDocumentType.ExternalCertificate => "Additional certificate",
            _ => type.ToString()
        };

    public sealed class InterviewPreparationInput
    {
        [StringLength(1000)]
        public string? Notes { get; set; }

        [DataType(DataType.Date)]
        public DateTime? ScheduledDate { get; set; }

        [DataType(DataType.Time)]
        public TimeSpan? ScheduledTime { get; set; }

        [Range(15, 240)]
        public int? DurationMinutes { get; set; }

        [StringLength(2048)]
        public string? LocationOrMeetingLink { get; set; }

        public InterviewPreparationDetails ToDetails() => new(
            Notes,
            ScheduledDate,
            ScheduledTime,
            DurationMinutes,
            LocationOrMeetingLink);
    }

    public sealed class ApplicationCandidate
    {
        public int TutorId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string PersonnelNumber { get; init; } = string.Empty;
        public string ProgrammeName { get; init; } = string.Empty;
        public int YearOfStudy { get; init; }
        public decimal OverallAverage { get; init; }
        public int ModuleCount { get; init; }
        public DateTime SubmittedAt { get; init; }
        public TutorStatus Status { get; init; }
        public TutorApplicationStage ApplicationStage { get; init; }
        public string? Email { get; init; }
        public string? PhoneNumber { get; init; }
        public string CampusOfStudy { get; init; } = string.Empty;
        public PreferredTutoringMode PreferredTutoringMode { get; init; }
        public string ReasonForTutoring { get; init; } = string.Empty;
        public string TeachingStyle { get; init; } = string.Empty;
        public string PreviousTutoringExperience { get; init; } = string.Empty;
        public string DemonstrationVideoUrl { get; init; } = string.Empty;
        public string? InterviewPreparationNotes { get; init; }
        public string? InterviewNotes { get; init; }
        public DateTime? InterviewScheduledAt { get; init; }
        public int? InterviewDurationMinutes { get; init; }
        public string? InterviewLocation { get; init; }
        public IReadOnlyList<CandidateDecision> DecisionHistory { get; init; }
            = Array.Empty<CandidateDecision>();
        public IReadOnlyList<CandidateModule> Modules { get; init; }
            = Array.Empty<CandidateModule>();
        public IReadOnlyList<CandidateDocument> Documents { get; init; }
            = Array.Empty<CandidateDocument>();

        public string PreferredTutoringModeLabel => PreferredTutoringMode switch
        {
            PreferredTutoringMode.FaceToFace => "Face-To-Face",
            PreferredTutoringMode.Online => "Online",
            PreferredTutoringMode.Both => "Face-To-Face and online",
            _ => PreferredTutoringMode.ToString()
        };

        public bool HasDemonstrationVideoLink => Uri.TryCreate(
                DemonstrationVideoUrl,
                UriKind.Absolute,
                out Uri? uri) &&
            (uri.Scheme == Uri.UriSchemeHttps ||
                uri.Scheme == Uri.UriSchemeHttp);

        public bool HasInterviewMeetingLink => Uri.TryCreate(
                InterviewLocation,
                UriKind.Absolute,
                out Uri? uri) &&
            (uri.Scheme == Uri.UriSchemeHttps ||
                uri.Scheme == Uri.UriSchemeHttp);

        public string Initials
        {
            get
            {
                string[] parts = DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return parts.Length switch
                {
                    0 => "?",
                    1 => parts[0][..1].ToUpperInvariant(),
                    _ => $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant()
                };
            }
        }
    }

    public sealed class CandidateModule
    {
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
    }

    public sealed class CandidateDocument
    {
        public int TutorDocumentId { get; init; }
        public TutorDocumentType DocumentType { get; init; }
        public string OriginalFileName { get; init; } = string.Empty;
    }

    public sealed class CandidateDecision
    {
        public TutorApplicationStage PreviousStage { get; init; }
        public TutorApplicationStage NewStage { get; init; }
        public string Notes { get; init; } = string.Empty;
        public string AdminName { get; init; } = string.Empty;
        public DateTime ReviewedAt { get; init; }

        public string Label => PreviousStage == NewStage
            ? "Preparation notes saved"
            : NewStage switch
            {
                TutorApplicationStage.Shortlisted => "Application shortlisted",
                TutorApplicationStage.Interview => "Moved to interview",
                TutorApplicationStage.Placement => "Moved to placement",
                TutorApplicationStage.Rejected => "Application rejected",
                _ => $"Moved to {NewStage}"
            };
    }
}
