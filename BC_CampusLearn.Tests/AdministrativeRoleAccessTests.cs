using System.Reflection;
using System.Security.Claims;
using BC_CampusLearn.Authentication;
using BC_CampusLearn.Migrations;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Pages.Account;
using BC_CampusLearn.Pages.Administrator.Admin;
using BC_CampusLearn.Pages.Administrator.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BC_CampusLearn.Tests;

public class AdministrativeRoleAccessTests
{
    [Theory]
    [InlineData(BcUserRole.Admin, true)]
    [InlineData(BcUserRole.SuperAdmin, true)]
    [InlineData(BcUserRole.Counsellor, false)]
    [InlineData(BcUserRole.Dev, false)]
    [InlineData(BcUserRole.HeadOfTutors, false)]
    [InlineData(BcUserRole.Student, false)]
    public async Task PlatformManagementPagesAllowAdminsButNotCounsellors(BcUserRole role, bool allowed)
    {
        using var services = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
        var provider = services.GetRequiredService<IAuthorizationPolicyProvider>();
        var authorization = services.GetRequiredService<IAuthorizationService>();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role.ToString())], "Test"));
        foreach (Type page in new[] { typeof(UsersAccessModel), typeof(BookingsModel), typeof(TutorPaymentsModel), typeof(AuditHistoryModel), typeof(CompensationModel) })
        {
            var policy = await AuthorizationPolicy.CombineAsync(provider, page.GetCustomAttributes<AuthorizeAttribute>(true));
            Assert.NotNull(policy);
            Assert.Equal(allowed, (await authorization.AuthorizeAsync(principal, null, policy)).Succeeded);
        }
    }

    [Theory]
    [InlineData(BcUserRole.Counsellor)]
    [InlineData(BcUserRole.Admin)]
    [InlineData(BcUserRole.SuperAdmin)]
    public void AdministrativeRolesLandOnAdministratorDashboard(BcUserRole role)
    {
        var page = new PostLoginModel(new CurrentUserService(role));
        Assert.Equal("/Administrator/Admin/Dashboard", Assert.IsType<RedirectToPageResult>(page.OnGet()).PageName);
    }

    [Fact]
    public void CounsellorRoleKeepsPersistedIdsAndUsesExplicitPromotionHierarchy()
    {
        Assert.Equal(4, (int)BcUserRole.Admin);
        Assert.Equal(5, (int)BcUserRole.SuperAdmin);
        Assert.Equal(8, (int)BcUserRole.Counsellor);
        Assert.True(BcUserRoleAccess.Rank(BcUserRole.Counsellor) < BcUserRoleAccess.Rank(BcUserRole.Admin));
        Assert.Equal(BcUserRole.Counsellor, UsersAccessModel.DemotionRole(BcUserRole.Admin, false));
        Assert.Equal(BcUserRole.Admin, UsersAccessModel.DemotionRole(BcUserRole.SuperAdmin, false));
    }

    [Fact]
    public void MigrationAllowsCounsellorWithoutReassigningExistingAccounts()
    {
        var operations = new AddCounsellorRole().UpOperations;
        Assert.Equal(2, operations.Count);
        Assert.IsType<DropCheckConstraintOperation>(operations[0]);
        var constraint = Assert.IsType<AddCheckConstraintOperation>(operations[1]);
        Assert.Equal("CK_BcUsers_Role", constraint.Name);
        Assert.Equal("[Role] BETWEEN 1 AND 8", constraint.Sql);
    }

    private sealed class CurrentUserService(BcUserRole role) : ICurrentUserService
    {
        public bool IsAuthenticated => true;
        public CurrentUser GetRequiredUser() => new(1, "STAFF1", "Staff", "staff@example.com", role);
    }
}
