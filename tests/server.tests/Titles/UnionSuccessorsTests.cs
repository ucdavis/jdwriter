using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Profiles;
using Server.Core.Standards;
using Server.Core.Titles;

namespace Server.Tests.Titles;

/// <summary>
/// Classes a union code may have replaced without the derived pairing seeing it (decided 2026-12-11):
/// the same job spelled two ways, or a JD naming a union whose members get their own code. An admin
/// confirms each; a confirmed pair supersedes the class like a derived one.
/// </summary>
public class UnionSuccessorsTests
{
    private static readonly TitleCodeIndex Reference = TitleCodeIndexParityTests.Index;

    [Theory]
    [InlineData("BEH HEALTH PSYCHIATRIC PROFL 4", "BEH HEALTH PSYCHTRC PROFL 4 HX", true)]
    [InlineData("CMPTL AND DATA SCI RSCH SPEC 3", "CMPTL & DATA SCI RSH SPEC 3 RP", true)]
    [InlineData("BEH HEALTH PSYCH PROFL 4 HX GF", "BEH HEALTH PSYCHTRC PROFL 4 HX", true)]
    [InlineData("BEH HEALTH PSYCHIATRIC PROFL 3", "BEH HEALTH PSYCHTRC PROFL 4 HX", false)] // another level
    [InlineData("BEH HEALTH PSYCHIATRIC MGR 4", "BEH HEALTH PSYCHTRC PROFL 4 HX", false)] // another role
    [InlineData("ADMIN OFCR 3", "ADMIN OFCR 3 CX", false)] // identical: the derivation's
    public void The_same_job_spelled_two_ways(string plain, string union, bool same) =>
        UnionSuccessors.SameTitle(plain, union).Should().Be(same);

    [Theory]
    [InlineData("HX - Health Care Professionals", "HX")]
    [InlineData("99 - Non-Represented (PPSM)", "99")]
    [InlineData(" tx", "TX")]
    [InlineData("", "")]
    public void A_JDs_union_is_its_leading_token(string union, string unit) =>
        UnionSuccessors.UnitOf(union).Should().Be(unit);

    [Fact]
    public void The_reference_misses_the_psychiatric_pairs_until_an_admin_confirms_them()
    {
        Reference.IsSuperseded("005726").Should().BeFalse("PSYCHIATRIC and PSYCHTRC are spelled differently");

        var confirmed = new TitleCodeIndex(Reference.All.Select(Copy), [("005726", "004464")]);

        confirmed.ResolveCode("005726").Should().Be("004464");
        confirmed.InUseTitleCodes().Select(t => t.Code).Should().NotContain("005726");
        confirmed.AllSupersessions().Should().ContainSingle(s => s.FromCode == "005726");
        confirmed.AllSupersessions().Select(s => s.FromCode).Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    [Fact]
    public void A_confirmed_pair_never_overrides_the_derivation_or_names_a_non_union_successor()
    {
        var derived = Reference.AllSupersessions().First(s => !s.FromTitle.Contains("GF", StringComparison.Ordinal));
        var other = Reference.AllSupersessions().First(s => s.ToCode != derived.ToCode);

        var index = new TitleCodeIndex(Reference.All.Select(Copy), [
            (derived.FromCode, other.ToCode), // the derivation already retires it
            ("004365", "005726"), // a plain code is no successor
            ("005726", "999999"), // no such code
        ]);

        index.ResolveCode(derived.FromCode).Should().Be(derived.ToCode);
        index.IsSuperseded("004365").Should().BeFalse();
        index.IsSuperseded("005726").Should().BeFalse();
        index.AllSupersessions().Should().HaveCount(Reference.AllSupersessions().Count);
    }

    // ------------------------------------------------------------------ the review

    private static TitleCode Copy(TitleCode t) =>
        new() { Code = t.Code, Title = t.Title, Source = t.Source, Function = t.Function, Family = t.Family, Grade = t.Grade };

    private static TitleCode Row(string code, string title, string source = "both") =>
        new() { Code = code, Title = title, Source = source };

    private static (AppDbContext Db, UnionSuccessors Review, TitleCodeService Titles) Seed(params JobDescription[] jds)
    {
        var db = TestDbContextFactory.CreateInMemory();
        db.TitleCodes.AddRange(
            Row("005726", "BEH HEALTH PSYCHIATRIC PROFL 4"),
            Row("004464", "BEH HEALTH PSYCHTRC PROFL 4 HX"),
            Row("006377", "BEH HEALTH PSYCH PROFL 4 HX GF"),
            Row("005720", "BEH HEALTH PSYCHIATRIC MGR 4", "matrix"),
            Row("007100", "CLIN RESEARCH CRD 2"),
            Row("007101", "CLIN RESEARCH COORDINATOR 2 HX"),
            Row("007200", "CUSTODIAN SR"),
            Row("007300", "LAB ANL 2"));
        db.JobDescriptions.AddRange(jds);
        db.SaveChanges();
        var titles = new TitleCodeService(db, new MemoryCache(new MemoryCacheOptions()));
        return (db, new UnionSuccessors(db, titles), titles);
    }

    private static int _file;

    private static JobDescription Jd(string code, string union, CorpusOrigin origin = CorpusOrigin.Export, DateTimeOffset? addedAt = null) =>
        new() { SourceFile = $"jd-{++_file}.xlsx", UcJobCode = code, UnionCode = union, Origin = origin, AddedAt = addedAt };

    [Fact]
    public async Task The_same_job_spelled_two_ways_is_proposed()
    {
        var (_, review, _) = Seed();

        var items = (await review.ReviewAsync()).Items;

        var psych = items.Should().ContainSingle(i => i.Code == "005726").Subject;
        psych.Suggestions.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Code = "004464", SameTitle = true });
        psych.UnionJds.Should().Be(0);
        // The grandfathered code is the same job too, and goes where the plain one goes.
        items.Should().Contain(i => i.Code == "006377" && i.Suggestions.Any(s => s.Code == "004464"));
        items.Should().NotContain(i => i.Code == "005720", "a manager is another job");
    }

    [Fact]
    public async Task The_first_JD_naming_a_union_that_issues_its_own_codes_flags_its_class()
    {
        var added = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);
        var (_, review, _) = Seed(
            Jd("007100", "HX - Health Care Professionals", addedAt: added),
            Jd("007100", "99 - Non-Represented (PPSM)"),
            Jd("007200", "SX - Service"), // represented without a suffixed code: normal
            Jd("007300", "HX", CorpusOrigin.Authored)); // written here, from the class's own union

        var items = (await review.ReviewAsync()).Items;

        var flagged = items.Should().ContainSingle(i => i.Code == "007100").Subject;
        flagged.Should().BeEquivalentTo(new { Jds = 2, UnionJds = 1, Units = new[] { "HX" }, LatestUnionJdAt = (DateTimeOffset?)added });
        flagged.Suggestions.Should().Contain(s => s.Code == "007101");
        items.Should().NotContain(i => i.Code == "007200" || i.Code == "007300");
        items[0].Code.Should().Be("007100", "the newest JD evidence comes first");
    }

    [Fact]
    public async Task A_flag_with_no_union_code_like_it_still_shows()
    {
        var (_, review, _) = Seed(Jd("007300", "CX - Clerical"));

        var item = (await review.ReviewAsync()).Items.Should().ContainSingle(i => i.Code == "007300").Subject;

        item.Suggestions.Should().BeEmpty();
        item.Units.Should().Equal("CX");
    }

    [Fact]
    public async Task Confirming_supersedes_the_class_and_undoing_restores_it()
    {
        var (_, review, titles) = Seed();

        await review.DecideAsync("5726", "004464", isMatch: true, userId: null);

        (await titles.GetAsync()).ResolveCode("005726").Should().Be("004464");
        var after = await review.ReviewAsync();
        after.Items.Should().NotContain(i => i.Code == "005726");
        after.Confirmed.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            FromCode = "005726", FromTitle = "BEH HEALTH PSYCHIATRIC PROFL 4", ToCode = "004464", ToTitle = "BEH HEALTH PSYCHTRC PROFL 4 HX",
        });

        await review.UndoAsync("005726", "004464");

        (await titles.GetAsync()).IsSuperseded("005726").Should().BeFalse();
        (await review.ReviewAsync()).Items.Should().Contain(i => i.Code == "005726");
    }

    [Fact]
    public async Task A_rejected_pair_is_not_offered_again_and_a_dismissed_class_stops_flagging()
    {
        var (_, review, _) = Seed(Jd("007100", "HX"));

        await review.DecideAsync("005726", "004464", isMatch: false, userId: null);
        await review.DecideAsync("007100", "", isMatch: false, userId: null);

        var result = await review.ReviewAsync();
        result.Items.Should().NotContain(i => i.Code == "005726" || i.Code == "007100");
        result.Dismissed.Should().ContainSingle().Which.Code.Should().Be("007100");

        await review.UndoAsync("007100", "");
        (await review.ReviewAsync()).Items.Should().Contain(i => i.Code == "007100");
    }

    [Fact]
    public async Task A_later_confirmation_replaces_an_earlier_one_and_lifts_a_dismissal()
    {
        var (db, review, _) = Seed();

        await review.DecideAsync("007100", "", isMatch: false, userId: null);
        await review.DecideAsync("007100", "007101", isMatch: true, userId: null);
        await review.DecideAsync("007100", "004464", isMatch: true, userId: null);

        db.UnionSuccessorDecisions.Should().ContainSingle().Which.Should().BeEquivalentTo(new { ToCode = "004464", IsMatch = true });
    }

    private sealed class NoStandards : IStandardsStore
    {
        public Task<StandardsIndex> GetIndexAsync(CancellationToken ct = default) => Task.FromResult(new StandardsIndex([]));

        public void Invalidate()
        {
        }
    }

    [Fact]
    public async Task A_plain_code_and_its_grandfathered_twin_both_retire_into_the_union_code()
    {
        // The case asked about (2026-12-11): BEH HEALTH PROF 4, 4 GF and 4 HX. Grandfathered employees
        // keep their code, but no new JD is written under it, and its JDs belong in the union class's
        // envelope. Confirming one pair must not undo the other.
        var (db, review, titles) = Seed(Jd("005726", "99"), Jd("005726", "99"), Jd("006377", "HX"));
        db.ClassProfiles.AddRange(
            new ClassProfile { Slug = "005726-beh-health-psychiatric-profl-4", UcJobCode = "005726", Title = "Beh Health Psychiatric Profl 4", EnvelopeSource = EnvelopeSource.Claude, CorpusSize = 2 },
            new ClassProfile { Slug = "006377-beh-health-psych-profl-4-hx-gf", UcJobCode = "006377", Title = "Beh Health Psych Profl 4 HX GF", EnvelopeSource = EnvelopeSource.Claude, CorpusSize = 1 });
        await db.SaveChangesAsync();

        (await review.ReviewAsync()).Items.Single(i => i.Code == "006377").Grandfathered.Should().BeTrue();
        await review.DecideAsync("005726", "004464", isMatch: true, userId: null);
        await review.DecideAsync("006377", "004464", isMatch: true, userId: null);

        var index = await titles.GetAsync();
        index.ResolveCode("005726").Should().Be("004464");
        index.ResolveCode("006377").Should().Be("004464");
        index.InUseTitleCodes().Select(t => t.Code).Should().Contain("004464").And.NotContain(["005726", "006377"]);
        (await review.ReviewAsync()).Confirmed.Select(p => p.FromCode).Should().BeEquivalentTo(["005726", "006377"]);

        await new SupersessionReconciler(db, titles, new NoStandards()).RetireAsync();

        var only = db.ClassProfiles.Should().ContainSingle().Subject;
        only.UcJobCode.Should().Be("004464");
        db.JobDescriptions.Should().OnlyContain(j => j.UcJobCode == "004464").And.HaveCount(3);
        db.JobDescriptions.Select(j => j.OriginalUcJobCode).Should().BeEquivalentTo(["005726", "005726", "006377"],
            "each JD still records the code its employee holds");
    }

    [Theory]
    [InlineData("005726", "007300", "isn't a current union code")]
    [InlineData("005726", "006377", "isn't a current union code")] // grandfathered
    [InlineData("004464", "006377", "already a union code")]
    [InlineData("005726", "", "Say which union code")]
    [InlineData("123456", "004464", "No UC job code")]
    public async Task Decisions_that_cannot_hold_are_refused(string from, string to, string message)
    {
        var (_, review, _) = Seed();

        var act = () => review.DecideAsync(from, to, isMatch: true, userId: null);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage($"*{message}*");
    }
}
