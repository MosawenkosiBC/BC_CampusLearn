using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BC_CampusLearn.Migrations
{
    /// <inheritdoc />
    public partial class AddTutorHeadReviewAlertPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TutorHeadReviewAlertPreferences",
                columns: table => new
                {
                    BcUserId = table.Column<int>(type: "int", nullable: false),
                    Channel = table.Column<int>(type: "int", nullable: false),
                    Frequency = table.Column<int>(type: "int", nullable: false),
                    DailySince = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NextDigestDate = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TutorHeadReviewAlertPreferences", x => x.BcUserId);
                    table.ForeignKey(
                        name: "FK_TutorHeadReviewAlertPreferences_BcUsers_BcUserId",
                        column: x => x.BcUserId,
                        principalTable: "BcUsers",
                        principalColumn: "BcUserId",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TutorHeadReviewAlertPreferences");
        }
    }
}
