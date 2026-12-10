using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Server.Controllers;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Jd;
using Server.Core.Profiles;
using Server.Core.Titles;
using Server.Tests.Profiles;

namespace Server.Tests.Controllers;

/// <summary>
/// A build from a department template reads the template's envelope at every step, so what the
/// department always requires is part of its starting point — not an addition to check.
/// </summary>
public class BuildControllerDepartmentTests
{
    private const string Slug = "009999-clin-nurse-2";

    private sealed class Titles : ITitleCodeService
    {
        private readonly TitleCodeIndex _index = new([]);
        public Task<TitleCodeIndex> GetAsync(CancellationToken ct = default) => Task.FromResult(_index);
        public void Invalidate() { }
    }

    private static JobEnvelope Envelope(params string[] certs)
    {
        var env = new JobEnvelope { Summary = "Provides nursing care." };
        var fn = new EnvelopeResponsibility { Ordinal = 0, FunctionName = "Patient care", PctTime = 100 };
        fn.Duties.Add(new EnvelopeDuty { Ordinal = 0, Text = "Assesses patients." });
        env.KeyResponsibilities.Add(fn);
        for (var i = 0; i < certs.Length; i++)
        {
            env.Items.Add(new EnvelopeListItem { Kind = EnvelopeListKind.RequiredCertification, Ordinal = i, Text = certs[i] });
        }

        return env;
    }

    private static async Task<(AppDbContext Db, int TemplateId, int OtherTemplateId)> Seed()
    {
        var db = TestDbContextFactory.CreateInMemory();
        var profile = new ClassProfile { Slug = Slug, Title = "Clin Nurse 2", UcJobCode = "009999", Envelope = Envelope("California RN license") };
        var other = new ClassProfile { Slug = "000001-other", Title = "Other", UcJobCode = "000001", Envelope = Envelope() };
        db.ClassProfiles.AddRange(profile, other);
        db.AppUsers.Add(new AppUser { NameIdentifier = "author", DisplayName = "Author" });
        await db.SaveChangesAsync();

        var json = JsonSerializer.Serialize(Envelope("California RN license", "ACLS certification"));
        var template = new DepartmentTemplate { ClassProfileId = profile.Id, BusinessUnit = "DVMED", Department = "Int Med Cardiology", JdCount = 4, EnvelopeJson = json };
        var elsewhere = new DepartmentTemplate { ClassProfileId = other.Id, BusinessUnit = "DVMED", Department = "Int Med Cardiology", JdCount = 4, EnvelopeJson = json };
        db.DepartmentTemplates.AddRange(template, elsewhere);
        await db.SaveChangesAsync();
        return (db, template.Id, elsewhere.Id);
    }

    private static BuildController Controller(AppDbContext db) =>
        new(new JdAssembler(new FakeStructuredLlm { HasApiKey = false }), new ClassProfileRepository(db, new Titles()), db,
            new FakeStructuredLlm { HasApiKey = false }, new AuthoredJdStore(db), new EnvelopeCheckCache(new MemoryCache(new MemoryCacheOptions())))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "author")], "test")),
                },
            },
        };

    private static BuildRequest Request(int? templateId) => new()
    {
        Slug = Slug,
        Department = "Int Med Cardiology",
        KeptResponsibilities = [new JdKeyResponsibility { FunctionName = "Patient care", PctTime = 100, Duties = ["Assesses patients."] }],
        KeptCerts = ["California RN license", "ACLS certification"],
        DepartmentTemplateId = templateId,
    };

    [Fact]
    public async Task A_license_the_department_template_lists_is_not_an_addition()
    {
        var (db, templateId, _) = await Seed();

        // From the class's envelope, the ACLS certification is an addition, and checking one needs a model.
        (await Controller(db).Check(Request(null), default))
            .Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(503);

        // From the department's, it is part of the template: nothing was added.
        var ok = (await Controller(db).Check(Request(templateId), default)).Should().BeOfType<OkObjectResult>().Subject;
        ((EnvelopeCheck)ok.Value!).Verdict.Should().Be(EnvelopeVerdict.InEnvelope);
    }

    [Fact]
    public async Task A_draft_remembers_its_template_and_another_class_s_template_is_refused()
    {
        var (db, templateId, otherTemplateId) = await Seed();

        var saved = (await Controller(db).SaveDraft(Request(templateId), default)).Should().BeOfType<OkObjectResult>().Subject;
        var id = (int)saved.Value!.GetType().GetProperty("authoredJdId")!.GetValue(saved.Value)!;
        db.AuthoredJds.Single(a => a.Id == id).DepartmentTemplateId.Should().Be(templateId);

        (await Controller(db).SaveDraft(Request(otherTemplateId), default)).Should().BeOfType<NotFoundObjectResult>();
        (await Controller(db).Check(Request(otherTemplateId), default)).Should().BeOfType<NotFoundObjectResult>();
    }
}
