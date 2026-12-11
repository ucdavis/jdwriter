using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Profiles;
using Server.Core.Standards;

namespace Server.Tests.Profiles;

/// <summary>
/// Department templates: which groups of a class's JDs qualify, building one, and putting its
/// envelope in place of the class's. Synthetic JDs only — the shape of the corpus, none of its text.
/// </summary>
public class DepartmentTemplatesTests
{
    private const string Code = "009999";

    private sealed class NoStandards : IStandardLookup
    {
        public Task<ClassStandardRecord?> ForTitleAsync(string title, CancellationToken ct = default) =>
            Task.FromResult<ClassStandardRecord?>(null);
    }

    private static DepartmentTemplates Service(AppDbContext db)
    {
        var llm = new FakeStructuredLlm { HasApiKey = false };
        return new DepartmentTemplates(db, llm, new Consolidator(llm), new EnvelopeSynthesizer(llm, new NoStandards()),
            NullLogger<DepartmentTemplates>.Instance);
    }

    private static int _file;

    private static JobDescription Jd(string unit, string department, params string[] licenses)
    {
        var jd = new JobDescription
        {
            SourceFile = $"synthetic/{++_file}", UcJobCode = Code, UcJobTitle = "CLIN NURSE 2", WorkingTitle = "Clinical Nurse",
            BusinessUnit = unit, DepartmentName = department, JobSummary = "Provides nursing care.", Origin = CorpusOrigin.Export,
        };
        var r = new JdResponsibility { Ordinal = 0, FunctionName = "Patient care", Pct = 100 };
        r.Duties.Add(new JdDuty { Ordinal = 0, Text = "Assesses patients and plans their care." });
        jd.Responsibilities.Add(r);
        for (var i = 0; i < licenses.Length; i++)
        {
            jd.Qualifications.Add(new JdQualificationItem { Kind = JdQualificationKind.License, Ordinal = i, Text = licenses[i] });
        }

        return jd;
    }

    private static async Task<(AppDbContext Db, ClassProfile Profile)> Seed(params JobDescription[] jds)
    {
        var db = TestDbContextFactory.CreateInMemory();
        var envelope = new JobEnvelope { Summary = "Provides nursing care." };
        envelope.Items.Add(new EnvelopeListItem { Kind = EnvelopeListKind.RequiredCertification, Ordinal = 0, Text = "California RN license" });
        var profile = new ClassProfile { Slug = $"{Code}-clin-nurse-2", Title = "Clin Nurse 2", UcJobCode = Code, Envelope = envelope };
        db.ClassProfiles.Add(profile);
        db.JobDescriptions.AddRange(jds);
        await db.SaveChangesAsync();
        return (db, profile);
    }

    private static JobDescription[] Cardiology(string unit, int count, params string[] licenses) =>
        [.. Enumerable.Range(0, count).Select(i => Jd(unit, i == 0 ? "Int Med Cardiolgy" : "INT MED CARDIOLOGY", licenses))];

    [Fact]
    public async Task Groups_by_unit_and_department_and_qualify_with_more_than_three_jds()
    {
        var (db, _) = await Seed(
        [
            .. Cardiology("DVMED", 4),
            .. Enumerable.Range(0, 3).Select(_ => Jd("DVMED", "PEDIATRICS")),
            .. Enumerable.Range(0, 4).Select(_ => Jd("DVCMP", "PLANT SCIENCES")),
            // Written here: no unit stated, so it joins its department's group.
            Jd("", "Int Med Cardiology"),
        ]);

        var groups = await Service(db).GroupsAsync();

        groups.Select(g => (g.Label, g.JdCount)).Should().Equal(
            ("Med: Int Med Cardiology", 5),
            ("Cmp: Plant Sciences", 4));
        groups[0].UnitName.Should().Be("UC Davis Health");
        groups.Should().OnlyContain(g => g.Qualifies && g.TemplateId == null);
    }

    [Fact]
    public async Task A_department_that_names_its_unit_is_grouped_under_it()
    {
        // As UCPath writes Health's: the unit at the head of the department, the business unit campus.
        var (db, profile) = await Seed(
        [
            .. Enumerable.Range(0, 3).Select(_ => Jd("DVCMP", "MED: INT MED CARDIOLOGY")),
            Jd("DVCMP", "MED:Int Med Cardiology"),
            .. Enumerable.Range(0, 4).Select(_ => Jd("DVCMP", "PLANT SCIENCES")),
        ]);
        var service = Service(db);

        var groups = await service.GroupsAsync();

        groups.Select(g => (g.Label, g.UnitName, g.JdCount)).Should().Equal(
            ("Med: Int Med Cardiology", "UC Davis Health", 4),
            ("Cmp: Plant Sciences", "Campus", 4));

        var template = await service.BuildAsync(profile.Id, groups[0].BusinessUnit, groups[0].Department);
        (template.BusinessUnit, template.Department, template.JdCount).Should().Be(("DVMED", "Int Med Cardiology", 4));
        (await service.GroupsAsync())[0].TemplateId.Should().Be(template.Id);
    }

    [Theory]
    [InlineData("DVCMP", "MED: INT MED CARDIOLOGY", "DVMED", "INT MED CARDIOLOGY")]
    [InlineData("DVCMP", "PLANT SCIENCES", "DVCMP", "PLANT SCIENCES")]
    [InlineData("", "Plant Sciences", "", "Plant Sciences")]
    public void A_unit_named_at_the_head_of_a_department_wins(string unit, string department, string expectedUnit, string expectedDepartment) =>
        DepartmentTemplates.Split(unit, department).Should().Be((expectedUnit, expectedDepartment));

    [Fact]
    public async Task Jds_sharing_a_department_code_are_one_group_however_it_is_spelled()
    {
        JobDescription Coded(string name)
        {
            var jd = Jd("DVMED", name);
            jd.DepartmentCode = "045100";
            return jd;
        }

        var (db, _) = await Seed(Coded("INT MED CARDIOLOGY"), Coded("INT MED CARDIOLOGY"), Coded("Internal Medicine - Cardiology"), Coded("CARDIOLOGY"));

        var group = (await Service(db).GroupsAsync()).Single();

        (group.Label, group.JdCount).Should().Be(("Med: Int Med Cardiology", 4));
    }

    [Fact]
    public async Task The_same_department_in_two_units_is_two_groups()
    {
        var (db, _) = await Seed([.. Cardiology("DVMED", 4), .. Cardiology("DVCMP", 4)]);

        var groups = await Service(db).GroupsAsync();

        groups.Select(g => g.Label).Should().Equal("Med: Int Med Cardiology", "Cmp: Int Med Cardiology");
    }

    [Fact]
    public async Task Names_the_licenses_most_of_a_department_requires_that_the_class_does_not()
    {
        var (db, _) = await Seed(
        [
            .. Cardiology("DVMED", 3, "California RN license", "ACLS certification"),
            Jd("DVMED", "INT MED CARDIOLOGY", "California RN license"),
        ]);

        var group = (await Service(db).GroupsAsync()).Single();

        group.CommonLicenses.Should().Equal("ACLS certification");
    }

    [Fact]
    public async Task Builds_a_template_from_the_department_s_jds_and_lists_it()
    {
        var (db, profile) = await Seed([.. Cardiology("DVMED", 4), .. Enumerable.Range(0, 4).Select(_ => Jd("DVMED", "PEDIATRICS"))]);
        var service = Service(db);

        var template = await service.BuildAsync(profile.Id, "DVMED", "int med cardiology");

        template.JdCount.Should().Be(4);
        template.Department.Should().Be("Int Med Cardiology");
        template.EnvelopeSource.Should().Be(EnvelopeSource.Deterministic, "no AI provider is configured here");
        DepartmentTemplates.EnvelopeOf(template).KeyResponsibilities.Should().NotBeEmpty();

        var listed = (await service.GroupsAsync()).Single(g => g.Label == "Med: Int Med Cardiology");
        listed.TemplateId.Should().Be(template.Id);
        listed.TemplateJdCount.Should().Be(4);

        // Rebuilding updates the same template.
        db.JobDescriptions.Add(Jd("DVMED", "INT MED CARDIOLOGY"));
        await db.SaveChangesAsync();
        (await service.BuildAsync(profile.Id, "DVMED", "Int Med Cardiology")).Id.Should().Be(template.Id);
        (await db.DepartmentTemplates.SingleAsync(t => t.Id == template.Id)).JdCount.Should().Be(5);
    }

    [Fact]
    public async Task Will_not_build_from_three_jds()
    {
        var (db, profile) = await Seed([.. Cardiology("DVMED", 3)]);

        var build = () => Service(db).BuildAsync(profile.Id, "DVMED", "Int Med Cardiology");

        await build.Should().ThrowAsync<InvalidOperationException>().WithMessage("*needs at least 4*");
        (await db.DepartmentTemplates.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_template_puts_its_envelope_in_place_of_the_class_s_and_only_for_its_own_class()
    {
        var (db, profile) = await Seed([.. Cardiology("DVMED", 4)]);
        var template = await Service(db).BuildAsync(profile.Id, "DVMED", "Int Med Cardiology");
        var other = new ClassProfile { Slug = "000001-other", Title = "Other", UcJobCode = "000001" };
        db.ClassProfiles.Add(other);
        await db.SaveChangesAsync();

        (await DepartmentTemplates.FindAsync(db, other, template.Id)).Should().BeNull();

        var loaded = await db.ClassProfiles.AsNoTracking().Include(p => p.Envelope).SingleAsync(p => p.Id == profile.Id);
        var found = await DepartmentTemplates.FindAsync(db, loaded, template.Id);
        DepartmentTemplates.Apply(loaded, found!);
        loaded.Envelope!.Summary.Should().Be(DepartmentTemplates.EnvelopeOf(template).Summary);
        loaded.Envelope.Items.Should().NotContain(i => i.Text == "California RN license" && i.Kind == EnvelopeListKind.OutOfEnvelope);
    }

    [Fact]
    public async Task A_template_is_cleaned_of_personal_details_when_saved()
    {
        var (db, profile) = await Seed();
        db.DepartmentTemplates.Add(new DepartmentTemplate
        {
            ClassProfileId = profile.Id, BusinessUnit = "DVMED", Department = "Int Med Cardiology", JdCount = 4,
            EnvelopeJson = """{"Summary":"Questions to jane.doe@ucdavis.edu","KeyResponsibilities":[]}""",
        });
        await db.SaveChangesAsync();

        (await db.DepartmentTemplates.SingleAsync()).EnvelopeJson.Should().NotContain("jane.doe");
    }

    [Fact]
    public async Task Removing_a_template_leaves_jds_written_from_it_on_the_class()
    {
        var (db, profile) = await Seed([.. Cardiology("DVMED", 4)]);
        var service = Service(db);
        var template = await service.BuildAsync(profile.Id, "DVMED", "Int Med Cardiology");

        (await service.RemoveAsync(template.Id)).Should().BeTrue();
        (await service.RemoveAsync(template.Id)).Should().BeFalse();
        (await service.GroupsAsync()).Single().TemplateId.Should().BeNull();
    }

    [Theory]
    [InlineData("DVMED", "Med", "UC Davis Health")]
    [InlineData("DVCMP", "Cmp", "Campus")]
    [InlineData("", "", "Unit not stated")]
    public void Units_read_as_authors_know_them(string code, string unit, string name)
    {
        BusinessUnits.Short(code).Should().Be(unit);
        BusinessUnits.Name(code).Should().Be(name);
    }
}
