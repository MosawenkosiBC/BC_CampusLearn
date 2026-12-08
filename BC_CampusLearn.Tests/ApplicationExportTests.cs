using System.IO.Compression;
using System.Xml.Linq;
using BC_CampusLearn.Data;
using BC_CampusLearn.Models.Entities;
using BC_CampusLearn.Pages.Administrator.Admin;
using BC_CampusLearn.Pages.Administrator.Tutors;
using BC_CampusLearn.Services.Applications;
using BC_CampusLearn.Services.Students;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BC_CampusLearn.Tests;

public class ApplicationExportTests
{
    private static readonly XNamespace S =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void SeniorTutorWorkbookMatchesTheShortlistingTemplate()
    {
        byte[] bytes = ApplicationWorkbook.CreateSeniorTutorApplications(
        [
            new("Applicant A", "Bachelor of Computing", 80.3m, 4, "Yes", "Strong candidate"),
            new("Applicant B", "Bachelor of Information Technology", 67.7m, 3, "No",
                "The candidate is entering their final year and has limited availability for tutoring next semester.")
        ]);

        using var zip = new ZipArchive(new MemoryStream(bytes));
        XDocument sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal(
            "Senior Tutor application shortlisting",
            CellText(sheet, "A1"));
        Assert.Equal("Tutor", CellText(sheet, "A3"));
        Assert.Equal("Yes/No", CellText(sheet, "E3"));
        Assert.Equal("Applicant A", CellText(sheet, "A4"));
        Assert.Equal("80.3", Cell(sheet, "C4").Element(S + "v")?.Value);
        Assert.Equal("Yes", CellText(sheet, "E4"));
        Assert.Equal("A3:F5", (string?)sheet.Descendants(S + "autoFilter").Single().Attribute("ref"));
        Assert.Equal("E4:E5", (string?)sheet.Descendants(S + "dataValidation").Single().Attribute("sqref"));
        Assert.Equal(3, sheet.Descendants(S + "cfRule").Count());
        Assert.Equal("1", (string?)sheet.Descendants(S + "sheetView").Single().Attribute("showGridLines"));

        XDocument styles = Read(zip, "xl/styles.xml");
        Assert.Equal(new[] { "FF404040", "FFF2F2F2" },
            styles.Root!.Element(S + "fills")!.Descendants(S + "fgColor")
                .Select(color => (string?)color.Attribute("rgb")).ToArray());
        XElement[] cellStyles = styles.Root!.Element(S + "cellXfs")!.Elements().ToArray();
        foreach (string address in new[] { "B4", "B5", "F4", "F5" })
        {
            XElement cell = Cell(sheet, address);
            XElement style = cellStyles[(int)cell.Attribute("s")!];
            Assert.Equal("1", (string?)style.Element(S + "alignment")?.Attribute("wrapText"));
            Assert.Null(cell.Parent!.Attribute("ht"));
        }

        XElement[] decisionStyles = styles.Root.Element(S + "dxfs")!.Elements().ToArray();
        var colors = sheet.Descendants(S + "cfRule").ToDictionary(
            rule => rule.Element(S + "formula")!.Value.Trim('"'),
            rule => (string?)decisionStyles[(int)rule.Attribute("dxfId")!]
                .Descendants(S + "bgColor").Single().Attribute("rgb"));
        Assert.Equal("FF70AD47", colors["Yes"]);
        Assert.Equal("FFFF0000", colors["No"]);
        Assert.Equal("FFFFC000", colors["Maybe"]);
    }

    [Fact]
    public async Task ShortlistExportReturnsEveryMatchingCandidateAsExcel()
    {
        await using ApplicationDbContext context = CreateContext();
        ProgrammeOfStudy programme = context.ProgrammesOfStudy.Single();
        var user = new BcUser
        {
            BcUserId = 1,
            DisplayName = "Shortlisted Tutor",
            PersonnelNumber = "ST1001",
            Email = "shortlist@example.test"
        };
        var module = new ProgrammeModule
        {
            ProgrammeModuleId = 1,
            ProgrammeId = programme.Id,
            Programme = programme,
            ModuleCode = "PRG101",
            ModuleName = "Programming",
            YearOfStudy = 1
        };
        var tutor = Tutor(1, user, programme);
        tutor.ApplicationStage = TutorApplicationStage.Shortlisted;
        tutor.TutorCourseModules.Add(new TutorCourseModule
        {
            Tutor = tutor,
            TutorId = tutor.TutorId,
            ProgrammeModule = module,
            ProgrammeModuleId = module.ProgrammeModuleId,
            IsActive = true
        });
        context.AddRange(user, module, tutor);
        await context.SaveChangesAsync();

        var page = new ApplicationsModel(context)
        {
            Stage = "shortlist"
        };
        FileContentResult result = Assert.IsType<FileContentResult>(
            await page.OnGetExportAsync(CancellationToken.None));

        Assert.Equal(ApplicationWorkbook.ContentType, result.ContentType);
        Assert.Contains("tutor-applications-shortlist-", result.FileDownloadName);
        using var zip = new ZipArchive(new MemoryStream(result.FileContents));
        XDocument sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal("Shortlisted Tutor", CellText(sheet, "A4"));
        Assert.Equal("PRG101", CellText(sheet, "E4"));
    }

    [Fact]
    public async Task SeniorTutorExportUsesTheCurrentFiltersWithoutPagination()
    {
        await using ApplicationDbContext context = CreateContext();
        ProgrammeOfStudy programme = context.ProgrammesOfStudy.Single();
        for (int index = 1; index <= 11; index++)
        {
            var user = new BcUser
            {
                BcUserId = index,
                DisplayName = $"Senior Applicant {index:00}",
                PersonnelNumber = $"ST{index:0000}",
                Email = $"senior{index}@example.test"
            };
            Tutor tutor = Tutor(index, user, programme);
            context.AddRange(user, tutor, new SeniorTutorApplication
            {
                SeniorTutorApplicationId = index,
                Tutor = tutor,
                TutorId = tutor.TutorId,
                AcademicAverage = 72 + index,
                Status = TutorAccountRequestStatus.Pending,
                SubmittedAt = new DateTime(2026, 10, index)
            });
        }
        await context.SaveChangesAsync();

        var page = new IndexModel(context, new StudentDetailsStub())
        {
            Tab = "senior-applications",
            ApplicationArchive = "current"
        };
        FileContentResult result = Assert.IsType<FileContentResult>(
            await page.OnGetExportSeniorApplicationsAsync(CancellationToken.None));

        Assert.Equal(ApplicationWorkbook.ContentType, result.ContentType);
        using var zip = new ZipArchive(new MemoryStream(result.FileContents));
        XDocument sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal(11, sheet.Descendants(S + "row")
            .Count(row => (int?)row.Attribute("r") >= 4));
    }

    private static ApplicationDbContext CreateContext()
    {
        var context = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        context.ProgrammesOfStudy.Add(new ProgrammeOfStudy
        {
            Id = 1,
            Name = "Bachelor of Computing"
        });
        context.SaveChanges();
        return context;
    }

    private static Tutor Tutor(
        int id,
        BcUser user,
        ProgrammeOfStudy programme) => new()
        {
            TutorId = id,
            BcUserId = user.BcUserId,
            BcUser = user,
            ProgrammeId = programme.Id,
            Programme = programme,
            OverallAverage = 78,
            YearOfStudy = 4,
            ReasonForTutoring = "Help students",
            TeachingStyle = "Practical",
            PreviousTutoringExperience = "Peer support",
            CampusOfStudy = "Pretoria",
            DemonstrationVideoUrl = "https://example.test/video",
            Status = TutorStatus.Pending,
            ApplicationStage = TutorApplicationStage.Submitted,
            SubmittedAt = new DateTime(2026, 10, 1)
        };

    private static XDocument Read(ZipArchive zip, string path)
    {
        using Stream stream = zip.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }

    private static XElement Cell(XDocument document, string reference) =>
        document.Descendants(S + "c").Single(cell =>
            (string?)cell.Attribute("r") == reference);

    private static string CellText(XDocument document, string reference) =>
        Cell(document, reference).Descendants(S + "t").Single().Value;

    private sealed class StudentDetailsStub : IStudentDetailsService
    {
        public Task<StudentDetailsResult> GetAsync(
            string personnelNumber,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudentDetailsResult(StudentDetailsStatus.Unavailable));
    }
}
