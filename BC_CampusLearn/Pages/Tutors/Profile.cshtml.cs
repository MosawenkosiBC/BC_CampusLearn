using BC_CampusLearn.Authentication;
using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Models.ViewModels;
using BC_CampusLearn.Services.Notifications;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BC_CampusLearn.Pages.Tutors;

public class ProfileModel : PageModel
{
    private const long MaximumProfileImageSize = 5 * 1024 * 1024;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<ProfileModel> _logger;

    public ProfileModel(
        ApplicationDbContext context,
        ICurrentUserService currentUserService,
        IWebHostEnvironment environment,
        ILogger<ProfileModel> logger)
    {
        _context = context;
        _currentUserService = currentUserService;
        _environment = environment;
        _logger = logger;
    }

    public string DisplayName { get; private set; } = string.Empty;

    public string FirstName { get; private set; } = string.Empty;

    public string Surname { get; private set; } = string.Empty;

    public string Initials { get; private set; } = string.Empty;

    public string StudentNumber { get; private set; } = string.Empty;

    public string EmailAddress { get; private set; } = string.Empty;

    public int YearOfStudy { get; private set; }

    public string ProgramOfStudy { get; private set; } = string.Empty;

    public string? ProfileImagePath { get; private set; }

    public string PhoneNumber { get; private set; } = string.Empty;

    [BindProperty]
    public IFormFile? ProfileImage { get; set; }

    [BindProperty]
    public TutorPhoneNumberInput PhoneInput { get; set; } = new();

    [BindProperty]
    public TutorModuleChangeRequestInput ModuleRequestInput { get; set; } = new();

    public bool OpenModuleRequestModal { get; private set; }

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    public bool IsModulesTab => string.Equals(Tab, "modules", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<TutorModuleOptionViewModel> ModulesAllowedToTutor { get; private set; }
        = Array.Empty<TutorModuleOptionViewModel>();

    public IReadOnlyList<TutorModuleOptionViewModel> ModulesAvailableToAdd { get; private set; }
        = Array.Empty<TutorModuleOptionViewModel>();

    public IReadOnlyList<TutorPendingModuleRequestViewModel> PendingModuleRequests { get; private set; }
        = Array.Empty<TutorPendingModuleRequestViewModel>();

    public IReadOnlyList<TutorModuleChangeRequest> ReviewedModuleRequests { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(
        CancellationToken cancellationToken)
    {
        bool loaded = await LoadProfileAsync(cancellationToken);
        if (!loaded)
        {
            return Forbid();
        }

        PhoneInput.PhoneNumber = PhoneNumber;
        ModuleRequestInput.RequestType = TutorModuleChangeRequestType.Add;
        return Page();
    }

    public async Task<IActionResult> OnPostUpdatePhoneAsync(CancellationToken cancellationToken)
    {
        RemoveModelStateEntriesExcept(nameof(PhoneInput));

        if (!ModelState.IsValid)
        {
            return await ReloadPageAsync(cancellationToken, populatePhoneInput: true);
        }

        CurrentUser currentUser = _currentUserService.GetRequiredUser();
        Tutor? tutor = await _context.Tutors.SingleOrDefaultAsync(
            item =>
                item.BcUserId == currentUser.BcUserId &&
                item.Status == TutorStatus.Approved &&
                item.IsActive,
            cancellationToken);
        if (tutor is null)
        {
            return Forbid();
        }

        tutor.PhoneNumber = PhoneInput.PhoneNumber!.Trim();
        tutor.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        TempData["PhoneNumberSaved"] = true;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteModuleRequestAsync(
        int requestId,
        CancellationToken cancellationToken)
        => await _context.Database.CreateExecutionStrategy().ExecuteAsync(
            () => DeleteModuleRequestCoreAsync(requestId, cancellationToken));

    private async Task<IActionResult> DeleteModuleRequestCoreAsync(
        int requestId,
        CancellationToken cancellationToken)
    {
        CurrentUser currentUser = _currentUserService.GetRequiredUser();
        await using var transaction = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        TutorModuleChangeRequest? request = await _context.TutorModuleChangeRequests
            .SingleOrDefaultAsync(item => item.TutorModuleChangeRequestId == requestId &&
                item.Tutor.BcUserId == currentUser.BcUserId &&
                item.Tutor.Status == TutorStatus.Approved &&
                item.Tutor.IsActive, cancellationToken);

        if (request is null)
        {
            return NotFound();
        }

        if (request.Status != TutorAccountRequestStatus.Pending)
        {
            TempData["ModuleRequestDeleteError"] = "This request has already been reviewed and can no longer be deleted.";
            return RedirectToPage(new { Tab = "modules" });
        }

        _context.TutorModuleChangeRequests.Remove(request);
        await _context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        TempData["ModuleRequestDeleted"] = true;
        return RedirectToPage(new { Tab = "modules" });
    }

    public async Task<IActionResult> OnPostRequestModuleChangeAsync(CancellationToken cancellationToken)
        => await _context.Database.CreateExecutionStrategy().ExecuteAsync(
            () => RequestModuleChangeCoreAsync(cancellationToken));

    private async Task<IActionResult> RequestModuleChangeCoreAsync(CancellationToken cancellationToken)
    {
        RemoveModelStateEntriesExcept(nameof(ModuleRequestInput));
        Tab = "modules";
        OpenModuleRequestModal = true;

        await using var requestTransaction = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;

        CurrentUser currentUser = _currentUserService.GetRequiredUser();
        var tutor = await _context.Tutors
            .Where(item =>
                item.BcUserId == currentUser.BcUserId &&
                item.Status == TutorStatus.Approved &&
                item.IsActive)
            .Select(item => new { item.TutorId, item.ProgrammeId })
            .SingleOrDefaultAsync(cancellationToken);
        if (tutor is null)
        {
            return Forbid();
        }

        if (!ModelState.IsValid)
        {
            return await ReloadPageAsync(cancellationToken, populatePhoneInput: true);
        }

        List<int> moduleIds = ModuleRequestInput.ProgrammeModuleIds
            .Where(moduleId => moduleId > 0)
            .Distinct()
            .ToList();
        ModuleRequestInput.ProgrammeModuleIds = moduleIds;

        if (moduleIds.Count == 0)
        {
            ModelState.AddModelError(
                "ModuleRequestInput.ProgrammeModuleIds",
                "Select at least one module.");
            return await ReloadPageAsync(cancellationToken, populatePhoneInput: true);
        }

        TutorModuleChangeRequestType requestType = ModuleRequestInput.RequestType!.Value;
        var programmeModules = await _context.ProgrammeModules
            .Where(module => moduleIds.Contains(module.ProgrammeModuleId))
            .Select(module => new
            {
                module.ProgrammeModuleId,
                module.ModuleCode,
                module.ModuleName
            })
            .ToListAsync(cancellationToken);
        List<int> programmeModuleIds = programmeModules
            .Select(module => module.ProgrammeModuleId)
            .ToList();
        List<int> assignedModuleIds = await _context.TutorCourseModules
            .Where(assignment => assignment.IsActive &&
                assignment.TutorId == tutor.TutorId &&
                moduleIds.Contains(assignment.ProgrammeModuleId))
            .Select(assignment => assignment.ProgrammeModuleId)
            .ToListAsync(cancellationToken);

        if (programmeModuleIds.Count != moduleIds.Count)
        {
            ModelState.AddModelError(
                "ModuleRequestInput.ProgrammeModuleIds",
                "Select valid modules.");
        }
        else if (requestType == TutorModuleChangeRequestType.Add && assignedModuleIds.Count > 0)
        {
            ModelState.AddModelError(
                "ModuleRequestInput.ProgrammeModuleIds",
                "One or more selected modules are already approved for you to tutor.");
        }
        else if (requestType == TutorModuleChangeRequestType.Remove &&
            assignedModuleIds.Distinct().Count() != moduleIds.Count)
        {
            ModelState.AddModelError(
                "ModuleRequestInput.ProgrammeModuleIds",
                "One or more selected modules are not currently assigned to you.");
        }

        bool duplicatePendingRequest = await _context.TutorModuleChangeRequests.AnyAsync(
            request => request.TutorId == tutor.TutorId &&
                moduleIds.Contains(request.ProgrammeModuleId) &&
                request.Status == TutorAccountRequestStatus.Pending,
            cancellationToken);
        if (duplicatePendingRequest)
        {
            ModelState.AddModelError(
                "ModuleRequestInput.ProgrammeModuleIds",
                "A change request for one or more selected modules is already pending.");
        }

        if (!ModelState.IsValid)
        {
            return await ReloadPageAsync(cancellationToken, populatePhoneInput: true);
        }

        DateTime submittedAt = DateTime.UtcNow;
        string? reason = string.IsNullOrWhiteSpace(ModuleRequestInput.Reason)
            ? null
            : ModuleRequestInput.Reason.Trim();
        _context.TutorModuleChangeRequests.AddRange(moduleIds.Select(moduleId =>
            new TutorModuleChangeRequest
            {
                TutorId = tutor.TutorId,
                ProgrammeModuleId = moduleId,
                RequestType = requestType,
                Status = TutorAccountRequestStatus.Pending,
                Reason = reason,
                SubmittedAt = submittedAt
            }));

        List<BcUser> administrators = await _context.BcUsers
            .AsNoTracking()
            .Where(user => user.IsAdministrativeAccessActive &&
                (user.Role == BcUserRole.Counsellor || user.Role == BcUserRole.Admin ||
                 user.Role == BcUserRole.SuperAdmin))
            .ToListAsync(cancellationToken);
        string requestAction = requestType == TutorModuleChangeRequestType.Add
            ? "add"
            : "remove";
        string moduleList = string.Join(
            Environment.NewLine,
            programmeModules
                .OrderBy(module => module.ModuleCode)
                .Select(module => $"• {NotificationEmailQueue.FormatModule(module.ModuleCode, module.ModuleName)}"));
        DateTimeOffset notificationTime = new(submittedAt, TimeSpan.Zero);
        foreach (BcUser administrator in administrators)
        {
            NotificationEmailQueue.Add(
                _context,
                $"module-change-request:{tutor.TutorId}:{submittedAt.Ticks}:{administrator.BcUserId}",
                administrator.Email,
                administrator.DisplayName,
                "Module change request submitted",
                $"{NotificationEmailQueue.Greeting(administrator.DisplayName)}" +
                $"{Environment.NewLine}{Environment.NewLine}" +
                $"{currentUser.DisplayName} submitted a request to {requestAction} " +
                $"{programmeModules.Count} module{(programmeModules.Count == 1 ? string.Empty : "s")}." +
                $"{Environment.NewLine}{Environment.NewLine}{moduleList}" +
                (reason is null
                    ? string.Empty
                    : $"{Environment.NewLine}{Environment.NewLine}Reason: {reason}"),
                "/Administrator/Modules?Tab=requests",
                notificationTime);
        }
        await _context.SaveChangesAsync(cancellationToken);

        TempData["ModuleRequestSaved"] = true;
        if (requestTransaction is not null)
            await requestTransaction.CommitAsync(cancellationToken);
        return RedirectToPage(new { Tab = "modules" });
    }

    public async Task<IActionResult> OnPostUploadProfileImageAsync(
        string? returnPage,
        CancellationToken cancellationToken)
    {
        if (ProfileImage is null || ProfileImage.Length == 0)
        {
            TempData["ProfileImageError"] = "Choose an image to upload.";
            return RedirectAfterProfileImageUpload(returnPage);
        }

        if (ProfileImage.Length > MaximumProfileImageSize)
        {
            TempData["ProfileImageError"] =
                "The profile image must be smaller than 5 MB.";
            return RedirectAfterProfileImageUpload(returnPage);
        }

        string? extension = ProfileImage.ContentType.ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => null
        };

        if (extension is null ||
            !await HasValidImageHeaderAsync(
                ProfileImage,
                extension,
                cancellationToken))
        {
            TempData["ProfileImageError"] =
                "Choose a JPG, PNG, or WebP image.";
            return RedirectAfterProfileImageUpload(returnPage);
        }

        CurrentUser currentUser =
            _currentUserService.GetRequiredUser();

        var tutor = await _context.Tutors
            .SingleOrDefaultAsync(
                item =>
                    item.BcUserId == currentUser.BcUserId &&
                    item.Status == TutorStatus.Approved &&
                    item.IsActive,
                cancellationToken);

        if (tutor is null)
        {
            return Forbid();
        }

        string relativeDirectory = Path.Combine(
            "uploads",
            "tutor-profiles",
            tutor.TutorId.ToString());
        string uploadDirectory = Path.Combine(
            _environment.WebRootPath,
            relativeDirectory);

        Directory.CreateDirectory(uploadDirectory);

        string fileName = $"{Guid.NewGuid():N}{extension}";
        string filePath = Path.Combine(uploadDirectory, fileName);
        string? previousProfileImagePath = tutor.ProfileImagePath;

        await using (FileStream destination = new(
            filePath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None))
        {
            await ProfileImage.CopyToAsync(
                destination,
                cancellationToken);
        }

        tutor.ProfileImagePath =
            $"/{relativeDirectory.Replace('\\', '/')}/{fileName}";
        tutor.UpdatedAt = DateTime.UtcNow;

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            TryDeleteFile(filePath, "new profile image after a failed database update");
            throw;
        }

        TryDeletePreviousProfileImage(
            previousProfileImagePath,
            uploadDirectory,
            tutor.TutorId);

        return RedirectAfterProfileImageUpload(returnPage);
    }

    private void TryDeletePreviousProfileImage(
        string? previousProfileImagePath,
        string uploadDirectory,
        int tutorId)
    {
        if (string.IsNullOrWhiteSpace(previousProfileImagePath))
        {
            return;
        }

        string normalizedPath = previousProfileImagePath
            .Replace('\\', '/')
            .TrimStart('/');
        string expectedPrefix = $"uploads/tutor-profiles/{tutorId}/";

        if (!normalizedPath.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            _logger.LogWarning(
                "Skipped deleting profile image outside tutor {TutorId}'s upload directory: {ProfileImagePath}",
                tutorId,
                previousProfileImagePath);
            return;
        }

        string fileName = normalizedPath[expectedPrefix.Length..];
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName.Contains('/') ||
            fileName.Contains('\\'))
        {
            _logger.LogWarning(
                "Skipped deleting an invalid profile image path for tutor {TutorId}: {ProfileImagePath}",
                tutorId,
                previousProfileImagePath);
            return;
        }

        string fullUploadDirectory = Path.GetFullPath(uploadDirectory);
        string oldFilePath = Path.GetFullPath(
            Path.Combine(fullUploadDirectory, fileName));
        string directoryPrefix = fullUploadDirectory.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        StringComparison pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!oldFilePath.StartsWith(directoryPrefix, pathComparison))
        {
            _logger.LogWarning(
                "Skipped deleting profile image outside tutor {TutorId}'s resolved upload directory: {ProfileImagePath}",
                tutorId,
                previousProfileImagePath);
            return;
        }

        TryDeleteFile(oldFilePath, "previous profile image");
    }

    private void TryDeleteFile(string filePath, string description)
    {
        try
        {
            if (System.IO.File.Exists(filePath))
            {
                System.IO.File.Delete(filePath);
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(
                exception,
                "Could not delete {Description} at {FilePath}",
                description,
                filePath);
        }
    }

    private IActionResult RedirectAfterProfileImageUpload(
        string? returnPage)
    {
        return !string.IsNullOrWhiteSpace(returnPage) &&
            Url.IsLocalUrl(returnPage)
                ? LocalRedirect(returnPage)
                : IsModulesTab
                    ? RedirectToPage(new { Tab = "modules" })
                    : RedirectToPage();
    }

    private async Task<IActionResult> ReloadPageAsync(
        CancellationToken cancellationToken,
        bool populatePhoneInput = false)
    {
        if (!await LoadProfileAsync(cancellationToken))
        {
            return Forbid();
        }

        if (populatePhoneInput)
        {
            PhoneInput.PhoneNumber = PhoneNumber;
        }

        return Page();
    }

    private async Task<bool> LoadProfileAsync(CancellationToken cancellationToken)
    {
        CurrentUser currentUser = _currentUserService.GetRequiredUser();
        var tutor = await _context.Tutors
            .AsNoTracking()
            .Where(item =>
                item.BcUserId == currentUser.BcUserId &&
                item.Status == TutorStatus.Approved &&
                item.IsActive)
            .Select(item => new
            {
                item.TutorId,
                item.ProgrammeId,
                item.BcUser.DisplayName,
                item.BcUser.PersonnelNumber,
                item.BcUser.Email,
                item.YearOfStudy,
                ProgramOfStudy = item.Programme.Name,
                item.ProfileImagePath,
                item.PhoneNumber,
                Modules = item.TutorCourseModules.Where(a => a.IsActive)
                    .OrderBy(module => module.ProgrammeModule.ModuleName)
                    .Select(module => new TutorModuleOptionViewModel
                    {
                        ProgrammeModuleId = module.ProgrammeModuleId,
                        ModuleCode = module.ProgrammeModule.ModuleCode,
                        ModuleName = module.ProgrammeModule.ModuleName
                    })
                    .ToList()
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (tutor is null)
        {
            return false;
        }

        DisplayName = !string.IsNullOrWhiteSpace(tutor.DisplayName)
            ? tutor.DisplayName
            : !string.IsNullOrWhiteSpace(currentUser.DisplayName)
                ? currentUser.DisplayName
                : "Tutor";
        StudentNumber = tutor.PersonnelNumber;
        EmailAddress = tutor.Email ?? string.Empty;
        YearOfStudy = tutor.YearOfStudy;
        ProgramOfStudy = tutor.ProgramOfStudy;
        ProfileImagePath = tutor.ProfileImagePath;
        PhoneNumber = tutor.PhoneNumber ?? string.Empty;
        ModulesAllowedToTutor = tutor.Modules;

        int[] assignedModuleIds = tutor.Modules
            .Select(module => module.ProgrammeModuleId)
            .ToArray();
        ModulesAvailableToAdd = await _context.ProgrammeModules
            .AsNoTracking()
            .Where(module => !assignedModuleIds.Contains(module.ProgrammeModuleId))
            .OrderBy(module => module.ModuleName)
            .Select(module => new TutorModuleOptionViewModel
            {
                ProgrammeModuleId = module.ProgrammeModuleId,
                ModuleCode = module.ModuleCode,
                ModuleName = module.ModuleName
            })
            .ToListAsync(cancellationToken);

        PendingModuleRequests = await _context.TutorModuleChangeRequests
            .AsNoTracking()
            .Where(request => request.TutorId == tutor.TutorId &&
                request.Status == TutorAccountRequestStatus.Pending)
            .OrderByDescending(request => request.SubmittedAt)
            .Select(request => new TutorPendingModuleRequestViewModel
            {
                RequestId = request.TutorModuleChangeRequestId,
                ModuleCode = request.ProgrammeModule.ModuleCode,
                ModuleName = request.ProgrammeModule.ModuleName,
                RequestType = request.RequestType
            })
            .ToListAsync(cancellationToken);

        ReviewedModuleRequests = await _context.TutorModuleChangeRequests.AsNoTracking()
            .Include(request => request.ProgrammeModule)
            .Where(request => request.TutorId == tutor.TutorId && request.Status != TutorAccountRequestStatus.Pending)
            .OrderByDescending(request => request.ReviewedAt).Take(10).ToListAsync(cancellationToken);

        string[] nameParts = DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        FirstName = nameParts.FirstOrDefault() ?? DisplayName;
        Surname = nameParts.Length > 1 ? string.Join(' ', nameParts.Skip(1)) : string.Empty;
        Initials = nameParts.Length > 1
            ? $"{nameParts[0][0]}{nameParts[^1][0]}".ToUpperInvariant()
            : nameParts.Length == 1 ? nameParts[0][..1].ToUpperInvariant() : "T";

        return true;
    }

    private void RemoveModelStateEntriesExcept(string prefix)
    {
        foreach (string key in ModelState.Keys
            .Where(key => !key.StartsWith(prefix, StringComparison.Ordinal))
            .ToList())
        {
            ModelState.Remove(key);
        }
    }

    internal static async Task<bool> HasValidImageHeaderAsync(
        IFormFile image,
        string extension,
        CancellationToken cancellationToken)
    {
        byte[] header = new byte[12];

        await using Stream stream = image.OpenReadStream();
        int bytesRead = await stream.ReadAsync(
            header.AsMemory(0, header.Length),
            cancellationToken);

        return extension switch
        {
            ".jpg" => bytesRead >= 3 &&
                header[0] == 0xFF &&
                header[1] == 0xD8 &&
                header[2] == 0xFF,
            ".png" => bytesRead >= 8 &&
                header.AsSpan(0, 8).SequenceEqual(
                    new byte[]
                    {
                        0x89, 0x50, 0x4E, 0x47,
                        0x0D, 0x0A, 0x1A, 0x0A
                    }),
            ".webp" => bytesRead >= 12 &&
                header.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                header.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
    }
}
