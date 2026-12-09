using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Ingest;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Server.Tests.Ingest;

/// <summary>
/// Personal details never reach the database in a job description, anything built from one, or a
/// kept original, whatever path saves them. Every name, address and number below is invented.
/// </summary>
public class StoredPersonalInfoTests
{
    private const string Recruiter = "Please direct any questions about this position to Pat Sample at: psample@example.edu.";
    private const string Cleaned = "Please direct any questions about this position to [removed] at: [removed].";

    [Fact]
    public async Task Every_save_of_a_jd_or_anything_built_from_one_is_cleaned()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        db.JobDescriptions.Add(new JobDescription
        {
            SourceFile = "export-a", UcJobCode = "007399", Origin = CorpusOrigin.Export,
            UcPathPositionNumber = "40912345",
            JobSummary = "Coordinates surveys. " + Recruiter,
            Responsibilities = [new JdResponsibility { FunctionName = "Evaluation", Duties = [new JdDuty { Text = "Emails results to psample@example.edu" }] }],
            Qualifications = [new JdQualificationItem { Kind = JdQualificationKind.KsaMin, Text = Recruiter }],
        });
        db.ProfileQualItems.Add(new ProfileQualItem { Text = Recruiter });
        db.EnvelopeDuties.Add(new EnvelopeDuty { Text = "Calls 530-555-0100 weekly." });
        db.AuthoredJdDuties.Add(new AuthoredJdDuty { Text = "Sends reports to reports@example.edu." });
        db.JobStandardItems.Add(new JobStandardItem { Text = "Standard text naming help@example.edu." });
        await db.SaveChangesAsync();

        var jd = await db.JobDescriptions.Include(j => j.Responsibilities).ThenInclude(r => r.Duties)
            .Include(j => j.Qualifications).SingleAsync();
        jd.JobSummary.Should().Be("Coordinates surveys. " + Cleaned);
        jd.UcPathPositionNumber.Should().Be("40912345");
        jd.Responsibilities.Single().Duties.Single().Text.Should().Be("Emails results to [removed]");
        jd.Qualifications.Single().Text.Should().Be(Cleaned);
        (await db.ProfileQualItems.SingleAsync()).Text.Should().Be(Cleaned);
        (await db.EnvelopeDuties.SingleAsync()).Text.Should().Be("Calls [removed] weekly.");

        (await db.AuthoredJdDuties.SingleAsync()).Text.Should().Contain("reports@example.edu",
            "an author's own JD in progress is theirs to see and edit");
        (await db.JobStandardItems.SingleAsync()).Text.Should().Contain("help@example.edu",
            "the official standards are not JD evidence");
    }

    [Fact]
    public async Task A_kept_hrtms_export_is_cleaned_and_keeps_its_position_numbers()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var html = $"<tr><td>UCPath Position Number</td><td>40912345</td></tr><p>{Recruiter}</p>";
        db.CorpusUploads.Add(Upload("JOB (40912345).html", CorpusUploadSource.Upload, Encoding.UTF8.GetBytes(html)));
        await db.SaveChangesAsync();

        var stored = await db.CorpusUploads.SingleAsync();
        Encoding.UTF8.GetString(stored.Content)
            .Should().Be($"<tr><td>UCPath Position Number</td><td>40912345</td></tr><p>{Cleaned}</p>");
        stored.SizeBytes.Should().Be(stored.Content.Length);
    }

    [Fact]
    public async Task A_pdf_original_is_kept_as_its_cleaned_text()
    {
        // A PDF can't be edited, and its metadata names its author: the text read from it is kept.
        using var db = TestDbContextFactory.CreateInMemory();
        var pdf = Pdf(
            "Job Summary",
            "Coordinates evaluation activities across the college and reports outcomes.",
            "Questions: Pat Sample (psample@example.edu)",
            "Minimum Qualifications include a bachelor's degree or equivalent experience.");
        db.CorpusUploads.Add(Upload("jd.pdf", CorpusUploadSource.Document, pdf));
        await db.SaveChangesAsync();

        var text = Encoding.UTF8.GetString((await db.CorpusUploads.SingleAsync()).Content);
        text.Should().Contain("Coordinates evaluation activities");
        text.Should().NotContain("psample").And.NotContain("Pat Sample").And.NotStartWith("%PDF");
    }

    [Fact]
    public void A_word_original_is_cleaned_in_place_and_still_parses_from_its_layout()
    {
        var docx = Docx((doc, main) => new Body(
            new Table(
                Row("UCPath Position Number", "40000001"),
                Row("Employee Name:", "Jane Doe"),
                Row("UC Job Title:", "LAB AST 1"),
                Row("UC Job Code:", "009605"),
                Row("Working Title:", "Greenhouse Technician"),
                Row("Job Summary", "Supports plant research. " + Recruiter)),
            new Table(
                Row("Key Responsibilities - Total percent of time must equal 100%"),
                Row("% TIME", "Function", "Duties"),
                Row("100%", "PLANT CARE", "Waters and feeds plants daily.")),
            new Paragraph(new Run(new Text("QUALIFICATIONS")))));

        var (cleaned, removed) = WordPersonalInfo.Remove(docx);

        removed.Should().Be(3);
        var text = TextExtractor.Extract(cleaned, "jd.docx", "").Text;
        text.Should().NotContain("Jane Doe").And.NotContain("Pat Sample").And.NotContain("psample");
        var record = WordJobDescriptions.TryParse(cleaned, "jd.docx")!;
        record.UcJobCode.Should().Be("009605");
        record.UcPathPositionNumber.Should().Be("40000001");
        record.JobSummary.Should().Be("Supports plant research. " + Cleaned);
        record.Responsibilities.Single().Duties.Should().Equal("Waters and feeds plants daily.");
    }

    [Fact]
    public void A_word_original_loses_its_email_links_and_the_names_of_its_authors()
    {
        var docx = Docx((doc, main) =>
        {
            doc.PackageProperties.Creator = "Jane Doe";
            doc.PackageProperties.LastModifiedBy = "Pat Sample";
            var link = main.AddHyperlinkRelationship(new Uri("mailto:psample@example.edu"), true);
            return new Body(
                new Paragraph(new Hyperlink(new Run(new Text("Email the lab"))) { Id = link.Id }),
                new Paragraph(new InsertedRun(new Run(new Text("Keeps the greenhouse log."))) { Author = "Jane Doe", Id = "1" }));
        });

        var (cleaned, _) = WordPersonalInfo.Remove(docx);

        using var doc = WordprocessingDocument.Open(new MemoryStream(cleaned), false);
        doc.PackageProperties.Creator.Should().BeEmpty();
        doc.PackageProperties.LastModifiedBy.Should().BeEmpty();
        var main = doc.MainDocumentPart!;
        main.HyperlinkRelationships.Should().BeEmpty();
        main.Document.Body!.InnerText.Should().Contain("Email the lab").And.Contain("Keeps the greenhouse log.");
        main.Document.Descendants<InsertedRun>().Single().Author!.Value.Should().BeEmpty();
    }

    [Fact]
    public void A_word_original_keeps_no_personal_detail_anywhere_in_its_package()
    {
        // Every place a Word file can carry a name that the reader of its text never sees.
        var docx = Docx((doc, main) =>
        {
            doc.PackageProperties.Creator = "Jane Doe";
            doc.PackageProperties.Title = "Jane Doe review";
            doc.PackageProperties.Subject = "For Jane Doe";
            doc.PackageProperties.Description = "Drafted by Jane Doe";
            doc.PackageProperties.Keywords = "jdoe";

            var app = doc.AddExtendedFilePropertiesPart();
            app.Properties = new DocumentFormat.OpenXml.ExtendedProperties.Properties(
                new DocumentFormat.OpenXml.ExtendedProperties.Manager("Jane Doe"),
                new DocumentFormat.OpenXml.ExtendedProperties.Company("UC Davis"));

            var custom = doc.AddCustomFilePropertiesPart();
            custom.Properties = new DocumentFormat.OpenXml.CustomProperties.Properties(
                new DocumentFormat.OpenXml.CustomProperties.CustomDocumentProperty(
                    new DocumentFormat.OpenXml.VariantTypes.VTLPWSTR("Jane Doe"))
                { FormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}", PropertyId = 2, Name = "Owner" });

            var xml = main.AddCustomXmlPart(CustomXmlPartType.CustomXml);
            using (var w = new StreamWriter(xml.GetStream(FileMode.Create)))
            {
                w.Write("<employee><name>Jane Doe</name></employee>");
            }

            var settings = main.AddNewPart<DocumentSettingsPart>();
            var template = settings.AddExternalRelationship(
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/attachedTemplate",
                new Uri("file:///C:/Users/jdoe/Templates/JD.dotx"));
            settings.Settings = new Settings(new AttachedTemplate { Id = template.Id });

            var footnotes = main.AddNewPart<FootnotesPart>();
            footnotes.Footnotes = new Footnotes(new Footnote(
                new Paragraph(new Run(new Text("Employee Name: Jane Doe")))) { Id = 1 });
            var endnotes = main.AddNewPart<EndnotesPart>();
            endnotes.Endnotes = new Endnotes(new Endnote(
                new Paragraph(new Run(new Text("Contact psample@example.edu")))) { Id = 1 });

            var signature = new OpenXmlUnknownElement("o", "signatureline", "urn:schemas-microsoft-com:office:office");
            signature.SetAttribute(new OpenXmlAttribute("o", "suggestedsigner", "urn:schemas-microsoft-com:office:office", "Jane Doe"));
            signature.SetAttribute(new OpenXmlAttribute("o", "suggestedsigneremail", "urn:schemas-microsoft-com:office:office", "jdoe@example.edu"));

            return new Body(
                new Paragraph(new Run(new Text("Supports plant research."))),
                new Paragraph(new DeletedRun(new Run(new DeletedText("Incumbent: Jane Doe"))) { Author = "Pat Sample", Id = "2" }),
                new Paragraph(new SimpleField(new Run(new Text("Email the lab"))) { Instruction = "HYPERLINK \"mailto:psample@example.edu\"" }),
                new Paragraph(new Run(new FieldChar { FieldCharType = FieldCharValues.Begin }),
                    new DeletedRun(new Run(new DeletedFieldCode("HYPERLINK \"mailto:jdoe@example.edu\""))) { Author = "Pat Sample", Id = "3" }),
                new SdtBlock(
                    new SdtProperties(new DataBinding { XPath = "/employee/name", StoreItemId = "{00000000-0000-0000-0000-000000000001}" }),
                    new SdtContentBlock(new Paragraph(new Run(new Text("Employee Name: Jane Doe"))))),
                new Paragraph(new Run(new Drawing(new DocumentFormat.OpenXml.Drawing.Wordprocessing.Inline(
                    new DocumentFormat.OpenXml.Drawing.Wordprocessing.DocProperties
                    {
                        Id = 1, Name = "Picture 1", Description = "Photo of Jane Doe, jdoe@example.edu",
                    })))),
                new Paragraph(new Run(signature)));
        });

        var (cleaned, _) = WordPersonalInfo.Remove(docx);

        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(cleaned));
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            var content = reader.ReadToEnd();
            content.Should().NotContain("Jane Doe", entry.FullName)
                .And.NotContain("jdoe", entry.FullName)
                .And.NotContain("Pat Sample", entry.FullName)
                .And.NotContain("psample", entry.FullName);
        }

        using var doc = WordprocessingDocument.Open(new MemoryStream(cleaned), false);
        doc.MainDocumentPart!.Document.Body!.InnerText.Should().Contain("Supports plant research.").And.Contain("Email the lab");
        doc.MainDocumentPart.CustomXmlParts.Should().BeEmpty();
        doc.CustomFilePropertiesPart.Should().BeNull();
    }

    [Fact]
    public void A_word_document_too_large_to_open_safely_is_refused()
    {
        // A few hundred kilobytes on the wire, tens of megabytes of XML once inflated.
        var docx = Docx((_, main) =>
        {
            var header = main.AddNewPart<HeaderPart>();
            header.Header = new Header(new Paragraph(new Run(new Text(new string('a', 26_000_000)))));
            return new Body(new Paragraph(new Run(new Text("Waters and feeds plants daily."))));
        });
        docx.Length.Should().BeLessThan(1_000_000);

        var open = () => WordPersonalInfo.Remove(docx);

        open.Should().Throw<ExtractionException>();
    }

    [Fact]
    public async Task An_original_that_cannot_be_checked_is_not_kept()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        db.CorpusUploads.Add(Upload("jd.docx", CorpusUploadSource.Document, Encoding.UTF8.GetBytes("Employee Name: Jane Doe")));

        var save = () => db.SaveChangesAsync();

        await save.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task A_failed_upload_that_cannot_be_checked_keeps_its_reason_but_not_its_bytes()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        var upload = Upload("jd.docx", CorpusUploadSource.Document, Encoding.UTF8.GetBytes("Employee Name: Jane Doe"));
        upload.Status = CorpusUploadStatus.Failed;
        upload.Error = "Not a Word document.";
        db.CorpusUploads.Add(upload);

        await db.SaveChangesAsync();

        var stored = await db.CorpusUploads.SingleAsync();
        stored.Content.Should().BeEmpty();
        stored.SizeBytes.Should().Be(0);
        stored.Error.Should().Be("Not a Word document.");
    }

    [Fact]
    public void A_word_document_with_nothing_personal_comes_back_unchanged()
    {
        var docx = Docx((_, _) => new Body(new Paragraph(new Run(new Text("Waters and feeds plants daily.")))));
        WordPersonalInfo.Remove(docx).Bytes.Should().BeSameAs(docx);
    }

    [Fact]
    public async Task What_was_stored_before_is_previewed_then_cleaned_only_when_asked()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"TestDb_{Guid.NewGuid():N}")
            .Options;
        using (var before = new StoredBeforeTheRule(options))
        {
            before.JobDescriptions.Add(new JobDescription
            {
                SourceFile = "export-a", UcJobCode = "007399", Origin = CorpusOrigin.Export, JobSummary = Recruiter,
                Responsibilities = [new JdResponsibility { FunctionName = "Evaluation", Duties = [new JdDuty { Text = "Calls 530-555-0100." }] }],
            });
            before.ProfileFunctionSampleDuties.Add(new ProfileFunctionSampleDuty { Text = "Calls 530-555-0100." });
            before.CorpusUploads.Add(Upload("Classify submission", CorpusUploadSource.Classify,
                Encoding.UTF8.GetBytes("Incumbent: Pat Sample\nCoordinates surveys.")));
            await before.SaveChangesAsync();
        }

        using var db = new AppDbContext(options);
        var preview = await StoredPersonalInfo.PlanAsync(db, apply: false);
        preview.Should().BeEquivalentTo(new { Applied = false, TextFiles = 1, WordFiles = 0, PdfFiles = 0, TextLines = 3 });
        preview.Lines.Select(l => l.Where).Should().Equal(
            "Corpus JD — title or summary", "Corpus JD — duty", "Class — sample duty");
        preview.Lines[0].Text.Should().Contain("[removed]").And.NotContain("psample");
        (await db.JobDescriptions.SingleAsync()).JobSummary.Should().Be(Recruiter, "a preview changes nothing");
        Encoding.UTF8.GetString((await db.CorpusUploads.SingleAsync()).Content).Should().Contain("Pat Sample");

        var applied = await StoredPersonalInfo.PlanAsync(db, apply: true);
        applied.Should().BeEquivalentTo(new { Applied = true, TextFiles = 1, TextLines = 3 });
        (await db.JobDescriptions.SingleAsync()).JobSummary.Should().Be(Cleaned);
        (await db.JdDuties.SingleAsync()).Text.Should().Be("Calls [removed].");
        (await db.ProfileFunctionSampleDuties.SingleAsync()).Text.Should().Be("Calls [removed].");
        Encoding.UTF8.GetString((await db.CorpusUploads.SingleAsync()).Content)
            .Should().Be("Incumbent: [removed]\nCoordinates surveys.");

        var again = await StoredPersonalInfo.PlanAsync(db, apply: true);
        again.Should().BeEquivalentTo(new { TextFiles = 0, TextLines = 0 });
    }

    [Fact]
    public async Task An_original_that_cant_be_read_is_skipped_and_left_as_it_is()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"TestDb_{Guid.NewGuid():N}")
            .Options;
        var broken = Encoding.ASCII.GetBytes("%PDF-1.7 not really a pdf, and Pat Sample psample@example.edu");
        using (var before = new StoredBeforeTheRule(options))
        {
            before.CorpusUploads.Add(Upload("broken.pdf", CorpusUploadSource.Document, broken));
            before.CorpusUploads.Add(Upload("Classify submission", CorpusUploadSource.Classify,
                Encoding.UTF8.GetBytes("Questions to psample@example.edu")));
            await before.SaveChangesAsync();
        }

        using var db = new AppDbContext(options);
        var plan = await StoredPersonalInfo.PlanAsync(db, apply: true);

        plan.Skipped.Should().Equal("broken.pdf");
        plan.TextFiles.Should().Be(1, "one unreadable file never stops the rest");
        (await db.CorpusUploads.SingleAsync(u => u.FileName == "broken.pdf")).Content.Should().Equal(broken);
    }

    /// <summary>Stands in for data saved before personal details were removed on every save.</summary>
    private sealed class StoredBeforeTheRule(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override bool RemovesPersonalInfo => false;
    }

    private static CorpusUpload Upload(string name, CorpusUploadSource source, byte[] content) => new()
    {
        FileName = name, Sha256 = Guid.NewGuid().ToString("N"), Source = source,
        Content = content, SizeBytes = content.Length, Status = CorpusUploadStatus.Filed,
    };

    private static TableRow Row(params string[] cells) =>
        new([.. cells.Select(c => new TableCell(new Paragraph(new Run(new Text(c) { Space = SpaceProcessingModeValues.Preserve }))))]);

    private static byte[] Docx(Func<WordprocessingDocument, MainDocumentPart, Body> body)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(body(doc, main));
            main.Document.Save();
        }

        return ms.ToArray();
    }

    private static byte[] Pdf(params string[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(595, 842);
        var y = 800;
        foreach (var line in lines)
        {
            page.AddText(line, 12, new UglyToad.PdfPig.Core.PdfPoint(50, y), font);
            y -= 20;
        }

        builder.DocumentInformation.Author = "Jane Doe";
        return builder.Build();
    }
}
