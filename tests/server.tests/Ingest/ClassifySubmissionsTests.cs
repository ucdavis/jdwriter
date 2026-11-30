using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Server.Core.Domain;
using Server.Core.Ingest;
using Server.Core.Intake;
using Server.Core.Titles;

namespace Server.Tests.Ingest;

/// <summary>
/// Every Classify submission is filed into a class: an HRTMS export under the code it states, and
/// anything else under the classifier's top match — once per distinct submission.
/// </summary>
public class ClassifySubmissionsTests
{
    private sealed class Titles : ITitleCodeService
    {
        private readonly TitleCodeIndex _index = new([]);
        public Task<TitleCodeIndex> GetAsync(CancellationToken ct = default) => Task.FromResult(_index);
        public void Invalidate() { }
    }

    /// <summary>Synthetic HRTMS export; labels copied verbatim from the parser.</summary>
    private static string Export(string code, string position, string working) =>
        "<html><body><table>"
        + $"<tr><td>UCPath Position Number</td><td>{position}</td></tr>"
        + "<tr><td>UC Job Title:</td><td>FARM LABORER</td></tr>"
        + $"<tr><td>UC Job Code:</td><td>{code}</td></tr>"
        + $"<tr><td>Working Title:</td><td>{working}</td></tr>"
        + "<tr><td>% Time</td><td>Function</td><td>Duties</td></tr>"
        + "<tr><td>100%</td><td>Harvest</td><td>• Picks crops</td></tr>"
        + "</table></body></html>";

    private static Classification Ranked(string code, string title) => new()
    {
        Distilled = new DistilledJd
        {
            WorkingTitle = "Evaluation Analyst",
            Summary = "Designs surveys and analyses study data.",
            Supervises = "no",
            Functions = [new DistilledFunction { Name = "Evaluation", PctTime = 62.5, Duties = ["Designs surveys"] }],
            Education = ["Bachelor's degree"],
            Ksas = ["Statistics"],
        },
        Matches = [new ClassificationMatch { Slug = $"{code}-x", Title = title, UcJobCode = code }],
    };

    [Fact]
    public async Task An_export_is_filed_under_the_code_it_states_not_the_classifier_guess()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var filer = new ClassifySubmissions(db, new Titles());

        var code = await filer.FileAsync(Export("004724", "40000003", "Field Hand"), Ranked("009605", "Lab Ast 1"), userId: null);

        code.Should().Be("004724");
        var jd = await db.JobDescriptions.SingleAsync();
        jd.Origin.Should().Be(CorpusOrigin.Classify);
        jd.AddedAt.Should().NotBeNull();
        jd.UcPathPositionNumber.Should().Be("40000003");
        var original = await db.CorpusUploads.SingleAsync();
        original.Status.Should().Be(CorpusUploadStatus.Filed);
        original.Source.Should().Be(CorpusUploadSource.Classify);
        Encoding.UTF8.GetString(original.Content).Should().Contain("Field Hand", "the original is kept for reparsing");
    }

    [Fact]
    public async Task Other_text_is_filed_under_the_top_match_as_the_classifier_read_it()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var filer = new ClassifySubmissions(db, new Titles());

        var code = await filer.FileAsync("We need an evaluation analyst to design surveys.", Ranked("007399", "Project Policy Anl 4"), null);

        code.Should().Be("007399");
        var jd = await db.JobDescriptions.Include(j => j.Responsibilities).Include(j => j.Qualifications).SingleAsync();
        jd.WorkingTitle.Should().Be("Evaluation Analyst");
        jd.Responsibilities.Single().Pct.Should().Be(63, "fractional distilled percentages are rounded");
        jd.Supervises.Should().BeFalse();
        jd.Qualifications.Select(q => q.Kind).Should().Contain(JdQualificationKind.Education);
        jd.SourceFile.Should().StartWith("classify/");
    }

    [Fact]
    public async Task The_same_submission_is_filed_once()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var filer = new ClassifySubmissions(db, new Titles());

        await filer.FileAsync("Same text.", Ranked("007399", "P"), null);
        var second = await filer.FileAsync("Same text.", Ranked("007399", "P"), null);

        second.Should().BeNull();
        (await db.JobDescriptions.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task With_no_match_the_original_is_kept_but_nothing_is_filed()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var filer = new ClassifySubmissions(db, new Titles());

        var code = await filer.FileAsync("Unclassifiable.", new Classification(), null);

        code.Should().BeNull();
        (await db.JobDescriptions.CountAsync()).Should().Be(0);
        (await db.CorpusUploads.SingleAsync()).Status.Should().Be(CorpusUploadStatus.Failed);
    }

    [Fact]
    public async Task A_pasted_export_never_replaces_a_record_it_did_not_create()
    {
        // The position number comes from pasted text any author controls. Replacing by it alone let
        // anyone delete the real exported JD for a position by pasting a fake with the same number.
        using var db = TestDbContextFactory.CreateInMemory();
        db.JobDescriptions.Add(new JobDescription
        {
            SourceFile = "real.html", UcJobCode = "004724", UcPathPositionNumber = "40000003",
            WorkingTitle = "The real one", Origin = CorpusOrigin.Export,
        });
        await db.SaveChangesAsync();
        var filer = new ClassifySubmissions(db, new Titles());

        await filer.FileAsync(Export("004724", "40000003", "Forged"), Ranked("004724", "F"), null);

        (await db.JobDescriptions.Select(j => j.WorkingTitle).ToListAsync()).Should().BeEquivalentTo(["The real one", "Forged"]);
    }

    [Fact]
    public async Task A_resubmitted_export_of_a_position_replaces_the_earlier_copy()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var filer = new ClassifySubmissions(db, new Titles());

        await filer.FileAsync(Export("004724", "40000003", "Field Hand"), Ranked("004724", "F"), null);
        await filer.FileAsync(Export("004724", "40000003", "Senior Field Hand"), Ranked("004724", "F"), null);

        (await db.JobDescriptions.SingleAsync()).WorkingTitle.Should().Be("Senior Field Hand");
    }

    [Fact]
    public void A_distilled_description_becomes_a_jd_record_its_own_work_in_order()
    {
        // The shape "Start a JD from this class" maps onto a class standard, and the corpus files.
        var jd = ClassifySubmissions.ToJobDescription(new DistilledJd
        {
            WorkingTitle = "Evaluation Analyst",
            Summary = "Evaluates program outcomes.",
            Supervises = "no",
            Functions =
            [
                new DistilledFunction { Name = "ANALYSIS", PctTime = 62.5, Duties = ["Analyzes data.", "Writes reports."] },
                new DistilledFunction { Name = "OTHER", PctTime = 37.5, Duties = ["Other duties."] },
            ],
            Education = ["Bachelor's degree", "or equivalent experience"],
            Ksas = ["Statistics."],
        });

        jd.WorkingTitle.Should().Be("Evaluation Analyst");
        jd.JobSummary.Should().Be("Evaluates program outcomes.");
        jd.Supervises.Should().BeFalse();
        jd.UcJobCode.Should().BeEmpty("it is not filed under any class until one is chosen");
        jd.Responsibilities.Select(r => (r.Ordinal, r.FunctionName, r.Pct)).Should().Equal((0, "ANALYSIS", 63), (1, "OTHER", 38));
        jd.Responsibilities[0].Duties.OrderBy(d => d.Ordinal).Select(d => d.Text).Should().Equal("Analyzes data.", "Writes reports.");
        jd.Qualifications.Should().Contain(q => q.Kind == JdQualificationKind.Education && q.Text == "Bachelor's degree; or equivalent experience");
        jd.Qualifications.Should().Contain(q => q.Kind == JdQualificationKind.KsaMin && q.Text == "Statistics.");
    }

    [Fact]
    public async Task Personal_details_are_never_filed()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var filer = new ClassifySubmissions(db, new Titles());

        await filer.FileAsync(
            "Employee Name: Jane Doe\nEmployee ID: 10234567\nWe need an evaluation analyst. Questions: jdoe@example.edu",
            Ranked("007399", "Project Policy Anl 4"), null);

        var original = Encoding.UTF8.GetString((await db.CorpusUploads.SingleAsync()).Content);
        original.Should().NotContain("Jane Doe").And.NotContain("10234567").And.NotContain("jdoe@");
        original.Should().Contain("We need an evaluation analyst", "the description itself is kept");
    }

    [Fact]
    public async Task An_exports_position_number_is_kept()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var filer = new ClassifySubmissions(db, new Titles());

        await filer.FileAsync(Export("004724", "40000003", "Field Hand"), Ranked("009605", "Lab Ast 1"), null);

        (await db.JobDescriptions.SingleAsync()).UcPathPositionNumber.Should().Be("40000003");
    }

    [Fact]
    public async Task Stored_submissions_are_cleaned_once_and_other_corpus_records_are_left_alone()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var raw = "Incumbent: Pat Sample\nCoordinates surveys. Contact psample@example.edu";
        db.CorpusUploads.Add(new CorpusUpload
        {
            FileName = "Classify submission", Sha256 = "a", Source = CorpusUploadSource.Classify,
            Content = Encoding.UTF8.GetBytes(raw), SizeBytes = raw.Length, Status = CorpusUploadStatus.Filed,
        });
        db.JobDescriptions.Add(new JobDescription
        {
            SourceFile = "classified-a", UcJobCode = "007399", Origin = CorpusOrigin.Classify,
            JobSummary = "Reports to Pat Sample. Email psample@example.edu or call 530-555-0100.",
            Responsibilities = [new JdResponsibility { FunctionName = "Evaluation", Duties = [new JdDuty { Text = "Emails results to psample@example.edu" }] }],
        });
        db.JobDescriptions.Add(new JobDescription
        {
            SourceFile = "export-b", UcJobCode = "007399", Origin = CorpusOrigin.Export,
            JobSummary = "Export text with recruiter@example.edu",
        });
        await db.SaveChangesAsync();

        var first = await ClassifySubmissions.RemoveStoredPersonalInfoAsync(db);
        first.Should().Be((1, 1));

        Encoding.UTF8.GetString((await db.CorpusUploads.SingleAsync()).Content)
            .Should().Be("Incumbent: [removed]\nCoordinates surveys. Contact [removed]");
        var classified = await db.JobDescriptions.Include(j => j.Responsibilities).ThenInclude(r => r.Duties)
            .SingleAsync(j => j.Origin == CorpusOrigin.Classify);
        classified.JobSummary.Should().Be("Reports to Pat Sample. Email [removed] or call [removed].",
            "a name inside a sentence is left alone by design");
        classified.Responsibilities.Single().Duties.Single().Text.Should().Be("Emails results to [removed]");
        (await db.JobDescriptions.SingleAsync(j => j.Origin == CorpusOrigin.Export)).JobSummary
            .Should().Contain("recruiter@example.edu", "only Classify submissions are in scope");

        (await ClassifySubmissions.RemoveStoredPersonalInfoAsync(db)).Should().Be((0, 0));
    }
}
