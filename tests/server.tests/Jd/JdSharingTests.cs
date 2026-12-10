using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Jd;

namespace Server.Tests.Jd;

/// <summary>
/// Sharing a finished JD by link: only its author shares it, only while it is finished, and whoever
/// works from it gets their own cleaned copy — never the author's notes, name or original.
/// </summary>
public class JdSharingTests
{
    private const string DraftState =
        """{"version":1,"workingTitle":"Greenhouse Tech","department":"Plant Sciences","notes":"Ask Pat about funding","resps":[{"name":"Plant care","duties":["Waters plants; questions to jane.doe@ucdavis.edu"]}]}""";

    private static async Task<(AppDbContext Db, int Alice, int Bob, int JdId)> Seed(AuthoredJdStatus status = AuthoredJdStatus.Ready)
    {
        var db = TestDbContextFactory.CreateInMemory();
        var profile = new ClassProfile { Slug = "009605-lab-ast-1", Title = "Lab Ast 1", UcJobCode = "009605" };
        var alice = new AppUser { NameIdentifier = "a", DisplayName = "Alice" };
        var bob = new AppUser { NameIdentifier = "b", DisplayName = "Bob" };
        db.AddRange(profile, alice, bob);
        await db.SaveChangesAsync();

        var jd = new AuthoredJd
        {
            ClassProfileId = profile.Id,
            Title = "Lab Ast 1",
            WorkingTitle = "Greenhouse Tech",
            Department = "Plant Sciences",
            UcJobCode = "009605",
            JobSummary = "Cares for research plants.",
            CreatedByUserId = alice.Id,
            Status = status,
            AssembledAt = DateTimeOffset.UtcNow,
            Notes = "Ask Pat about funding",
            DraftState = DraftState,
            InCorpus = true,
            KeyResponsibilities =
            [
                new AuthoredJdResponsibility
                {
                    Ordinal = 0, FunctionName = "Plant care", PctTime = 100,
                    Duties = [new AuthoredJdDuty { Ordinal = 0, Text = "Waters plants; questions to jane.doe@ucdavis.edu" }],
                },
            ],
            Items =
            [
                new AuthoredJdListItem { Kind = AuthoredJdListKind.LicensesCertifications, Ordinal = 0, Text = "Pesticide applicator certificate" },
                new AuthoredJdListItem { Kind = AuthoredJdListKind.AuthorAddition, Ordinal = 0, Text = "Pesticide applicator certificate" },
            ],
            ComplianceEdits = [new ComplianceEdit { Section = "summary", Before = "a", After = "b", Reason = "r" }],
        };
        db.AuthoredJds.Add(jd);
        await db.SaveChangesAsync();
        return (db, alice.Id, bob.Id, jd.Id);
    }

    [Fact]
    public async Task Only_the_author_shares_a_jd_and_sharing_twice_keeps_one_link()
    {
        var (db, alice, bob, id) = await Seed();

        (await JdSharing.ShareAsync(db, id, bob)).Outcome.Should().Be(ShareOutcome.NotFound);
        (await JdSharing.ShareAsync(db, id, null)).Outcome.Should().Be(ShareOutcome.NotFound);

        var first = await JdSharing.ShareAsync(db, id, alice);
        var second = await JdSharing.ShareAsync(db, id, alice);
        first.Outcome.Should().Be(ShareOutcome.Shared);
        second.Key.Should().Be(first.Key!.Value);
    }

    [Fact]
    public async Task A_draft_cannot_be_shared()
    {
        var (db, alice, _, id) = await Seed(AuthoredJdStatus.Draft);

        (await JdSharing.ShareAsync(db, id, alice)).Outcome.Should().Be(ShareOutcome.NotFinished);
        (await db.AuthoredJds.SingleAsync()).ShareKey.Should().BeNull();
    }

    [Fact]
    public async Task The_link_shows_the_jd_s_text_cleaned_and_nothing_about_its_author()
    {
        var (db, alice, _, id) = await Seed();
        var key = (await JdSharing.ShareAsync(db, id, alice)).Key!.Value;

        var preview = await JdSharing.PreviewAsync(db, key);

        preview!.Slug.Should().Be("009605-lab-ast-1");
        preview.WorkingTitle.Should().Be("Greenhouse Tech");
        preview.Responsibilities.Single().Duties.Single().Should().NotContain("jane.doe");
        preview.Sections.Should().ContainSingle().Which.Label.Should().Be("Licenses and certifications");
        var json = JsonSerializer.Serialize(preview);
        json.Should().NotContain("Alice").And.NotContain("Ask Pat").And.NotContain("jane.doe");
    }

    [Fact]
    public async Task The_link_stops_working_when_sharing_stops_or_the_jd_is_reopened_as_a_draft()
    {
        var (db, alice, bob, id) = await Seed();
        var key = (await JdSharing.ShareAsync(db, id, alice)).Key!.Value;

        (await JdSharing.StopAsync(db, id, bob)).Should().BeFalse("only its author stops sharing it");
        (await JdSharing.PreviewAsync(db, key)).Should().NotBeNull();

        var jd = await db.AuthoredJds.SingleAsync();
        jd.Status = AuthoredJdStatus.Draft;
        await db.SaveChangesAsync();
        (await JdSharing.PreviewAsync(db, key)).Should().BeNull("a JD reopened as a draft isn't finished");
        (await JdSharing.CopyAsync(db, key, bob)).Should().BeNull();

        jd.Status = AuthoredJdStatus.Ready;
        await db.SaveChangesAsync();
        (await JdSharing.StopAsync(db, id, alice)).Should().BeTrue();
        (await JdSharing.PreviewAsync(db, key)).Should().BeNull();
        (await JdSharing.PreviewAsync(db, Guid.NewGuid())).Should().BeNull();
    }

    [Fact]
    public async Task Working_from_a_shared_jd_gives_the_reader_their_own_clean_draft()
    {
        var (db, alice, bob, id) = await Seed();
        var key = (await JdSharing.ShareAsync(db, id, alice)).Key!.Value;

        var copy = await JdSharing.CopyAsync(db, key, bob);

        copy!.Value.Slug.Should().Be("009605-lab-ast-1");
        var mine = await db.AuthoredJds
            .Include(a => a.KeyResponsibilities).ThenInclude(r => r.Duties)
            .Include(a => a.Items).Include(a => a.ComplianceEdits)
            .SingleAsync(a => a.Id == copy.Value.Id);
        mine.CreatedByUserId.Should().Be(bob);
        mine.Status.Should().Be(AuthoredJdStatus.Draft);
        mine.AssembledAt.Should().BeNull("it opens in the builder, to be checked");
        mine.InCorpus.Should().BeFalse();
        mine.ShareKey.Should().BeNull("sharing is the author's choice, and the copy is someone else's");
        mine.Notes.Should().BeEmpty();
        mine.ComplianceEdits.Should().BeEmpty();
        mine.CorpusKey.Should().NotBe((await db.AuthoredJds.SingleAsync(a => a.Id == id)).CorpusKey);
        mine.KeyResponsibilities.Single().Duties.Single().Text.Should().NotContain("jane.doe");
        mine.Items.Should().HaveCount(2);

        using var state = JsonDocument.Parse(mine.DraftState!);
        state.RootElement.GetProperty("notes").GetString().Should().BeEmpty();
        state.RootElement.GetProperty("workingTitle").GetString().Should().Be("Greenhouse Tech");
        mine.DraftState.Should().NotContain("jane.doe").And.NotContain("Ask Pat");

        var original = await db.AuthoredJds.Include(a => a.KeyResponsibilities).ThenInclude(r => r.Duties).SingleAsync(a => a.Id == id);
        original.Notes.Should().Be("Ask Pat about funding", "the original is never changed");
        original.DraftState.Should().Be(DraftState);
    }
}
