using BC_CampusLearn.Authentication;
using BC_CampusLearn.Models.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BC_CampusLearn.Pages.Account;

[Authorize]
public class PostLoginModel : PageModel
{
    private readonly ICurrentUserService _currentUserService;

    public PostLoginModel(
        ICurrentUserService currentUserService)
    {
        _currentUserService = currentUserService;
    }

    public IActionResult OnGet()
    {
        CurrentUser currentUser =
            _currentUserService.GetRequiredUser();

        if (currentUser.Role == BcUserRole.Student &&
            string.IsNullOrWhiteSpace(currentUser.PersonnelNumber))
        {
            return RedirectToPage("/Account/AccessDenied");
        }

        string dashboardPage = currentUser.Role switch
        {
            BcUserRole.Tutor or BcUserRole.SeniorTutor or
                BcUserRole.HeadOfTutors =>
                "/Tutors/TutorDashboard",
            BcUserRole.Counsellor or BcUserRole.Admin or BcUserRole.SuperAdmin or BcUserRole.Dev =>
                "/Administrator/Admin/Dashboard",
            _ => "/Student/Dashboard"
        };

        return RedirectToPage(dashboardPage);
    }
}
