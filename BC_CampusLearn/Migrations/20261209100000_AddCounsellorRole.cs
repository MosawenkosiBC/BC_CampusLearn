using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BC_CampusLearn.Migrations;

public partial class AddCounsellorRole : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("CK_BcUsers_Role", "BcUsers");
        migrationBuilder.AddCheckConstraint("CK_BcUsers_Role", "BcUsers", "[Role] BETWEEN 1 AND 8");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Do not silently change existing Counsellor accounts during rollback.
        migrationBuilder.DropCheckConstraint("CK_BcUsers_Role", "BcUsers");
        migrationBuilder.AddCheckConstraint("CK_BcUsers_Role", "BcUsers", "[Role] BETWEEN 1 AND 7");
    }
}
