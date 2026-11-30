using FluentAssertions;
using Server.Core.Domain;
using Server.Core.Titles;

namespace Server.Tests.Titles;

/// <summary>
/// The extension of supersession beyond the POC, over the full title reference: the CX, TX, RX, HX
/// and SV units, and successors the reference has not yet seen on payroll.
///
/// The POC derived RP pairs with both sides on payroll only, so there is no oracle for these: the
/// expectations below were read off the reference by hand. The traps are the suffixes that look
/// like units and are not — NEX (non-exempt), PD — because retiring a live class hides it from
/// browse and refiles its JDs under another one.
/// </summary>
public class UnionSupersessionTests
{
    private static readonly TitleCodeIndex Index = TitleCodeIndexParityTests.Index;

    private static IEnumerable<Supersession> Unit(string unit) =>
        Index.AllSupersessions().Where(s => s.ToTitle.Split(' ').Contains(unit));

    private static bool FromGrandfathered(Supersession s) => s.FromTitle.Split(' ').Contains("GF");

    private static IEnumerable<Supersession> OnPayroll(IEnumerable<Supersession> pairs) =>
        pairs.Where(s => !FromGrandfathered(s) && Index.FindByCode(s.ToCode)!.OnPayroll);

    private static IEnumerable<Supersession> NotYetOnPayroll(IEnumerable<Supersession> pairs) =>
        pairs.Where(s => !FromGrandfathered(s) && !Index.FindByCode(s.ToCode)!.OnPayroll);

    private static IEnumerable<Supersession> Grandfathered(IEnumerable<Supersession> pairs) =>
        pairs.Where(FromGrandfathered);

    [Fact]
    public void Each_unit_contributes_its_pairs()
    {
        // A plain code retired into a union code on payroll.
        OnPayroll(Unit("RP")).Should().HaveCount(29, "the POC's RP pairs are unchanged");
        OnPayroll(Unit("CX")).Should().HaveCount(24);
        OnPayroll(Unit("TX")).Should().HaveCount(12);
        OnPayroll(Unit("HX")).Should().HaveCount(7);
        OnPayroll(Unit("RX")).Should().HaveCount(2);
        OnPayroll(Unit("SV")).Should().HaveCount(32);

        // A plain code retired into a union code only in the reference's matrix, not yet seen on payroll.
        NotYetOnPayroll(Unit("RP")).Should().HaveCount(12);
        NotYetOnPayroll(Unit("CX")).Should().HaveCount(16);
        NotYetOnPayroll(Unit("TX")).Should().HaveCount(29);
        NotYetOnPayroll(Unit("HX")).Should().HaveCount(8);
        NotYetOnPayroll(Unit("RX")).Should().HaveCount(9);
        NotYetOnPayroll(Unit("SV")).Should().HaveCount(10);

        // A grandfathered (GF) code swept into the new union code.
        Grandfathered(Unit("RP")).Should().HaveCount(6);
        Grandfathered(Unit("CX")).Should().HaveCount(7);
        Grandfathered(Unit("TX")).Should().HaveCount(13);
        Grandfathered(Unit("HX")).Should().HaveCount(16);
        Grandfathered(Unit("SV")).Should().HaveCount(1);

        Index.AllSupersessions().Should().HaveCount(233);
    }

    [Theory]
    [InlineData("007709", "005183", "FINANCIAL ANL 3 CX")]
    [InlineData("006205", "004486", "RSCH ADM 2 CX")]
    [InlineData("000520", "006375", "SYS ADM 4 TX")]
    [InlineData("009453", "005304", "ATH TRAINER 1 HX")]
    [InlineData("007146", "005303", "EHS SPEC 3 RX")]
    [InlineData("004500", "004972", "ACAD ACHIEVEMENT CNSLR 2 SV")]
    [InlineData("004545", "005141", "STDT ACAD ADVISOR 3 SV")]
    public void A_non_represented_code_is_retired_in_favour_of_its_union_successor(
        string from, string to, string toTitle)
    {
        Index.IsSuperseded(from).Should().BeTrue();
        Index.ResolveCode(from).Should().Be(to);
        Index.SupersededBy(from)!.ToTitle.Should().Be(toTitle);
        Index.IsSuperseded(to).Should().BeFalse("{0} is the live successor", to);
        Index.InUseTitleCodes().Select(t => t.Code).Should().NotContain(from).And.Contain(to);
    }

    [Fact]
    public void A_union_suffix_after_a_variant_pairs_with_that_variant()
    {
        // "EHS SPEC 2 NEX" is the retired class; NEX belongs to both sides of the pair.
        Index.SupersededBy("007145")!.ToTitle.Should().Be("EHS SPEC 2 NEX RX");
    }

    [Fact]
    public void Non_exempt_is_an_flsa_variant_not_a_union()
    {
        // SRA 2 and SRA 2 NEX are both current. Reading NEX as a unit would retire SRA 2 and refile
        // its 118 JDs under the non-exempt class.
        Index.IsSuperseded("009612").Should().BeFalse();
        Index.IsSuperseded("009617").Should().BeFalse();
    }

    [Fact]
    public void Per_diem_and_non_exempt_variants_are_never_successors()
    {
        // SV used to be listed here as a supervisor variant. It is the Student Services and Advising
        // Professionals bargaining unit, and its codes do replace their predecessors (see above).
        Index.AllSupersessions()
            .Where(s => s.ToTitle.EndsWith(" PD", StringComparison.Ordinal)
                        || s.ToTitle.EndsWith(" NEX", StringComparison.Ordinal))
            .Should().BeEmpty();
    }

    [Theory]
    [InlineData("004019", "004980", "ADVOCATE 4 SV")]
    [InlineData("004515", "004981", "CAREER SVC SPEC 2 SV")]
    [InlineData("004161", "005409", "TRAINER 1 RX")]
    [InlineData("007594", "005394", "HR GENERALIST 1 CX")]
    [InlineData("006149", "005464", "INSTRUCTIONAL DESIGNER 2 TX")]
    [InlineData("009403", "005225", "BIOINFORMATICS PROGR 1 RP")]
    public void A_union_successor_not_yet_on_payroll_still_retires_its_predecessor(
        string from, string to, string toTitle)
    {
        // The reference's payroll list predates these accretions, so the union code looks merely
        // possible and the code it replaced looks live. Keeping them apart left "Advocate 4 SV"
        // unmatched to "Advocate 4".
        Index.FindByCode(to)!.OnPayroll.Should().BeFalse("this case is about a successor not yet on payroll");
        Index.SupersededBy(from)!.ToTitle.Should().Be(toTitle);
        Index.ResolveCode(from).Should().Be(to);
        Index.FindByCode(to)!.IsInUse.Should().BeTrue("it holds its predecessor's positions");
        Index.InUseTitleCodes().Select(t => t.Code).Should().NotContain(from).And.Contain(to);
    }

    [Fact]
    public void Nothing_is_retired_when_the_plain_code_is_not_on_payroll()
    {
        // FINANCIAL AID OFCR 4 is itself matrix-only, so there is nothing on payroll to retire, and
        // its SV code stays merely possible.
        Index.IsSuperseded("004528").Should().BeFalse();
        Index.AllSupersessions().Should().NotContain(s => s.FromCode == "004528");
    }

    [Theory]
    [InlineData("000442", "004899")] // RSCH AND DEV ENGR 4
    [InlineData("006392", "004899")] // RSCH AND DEV ENGR 4 TX GF
    [InlineData("006147", "005466")] // INSTRUCTIONAL DESIGNER 4
    [InlineData("006078", "005466")] // INSTRUCTIONAL DESIGNER 4 GF
    [InlineData("006428", "005466")] // INSTRUCTIONAL DESIGNER 4 TX GF
    public void A_grandfathered_code_is_never_a_successor_and_is_swept_into_the_new_code(string from, string to)
    {
        // New job descriptions always go under the new code, never a grandfathered one, so the
        // plain code and every GF variant retire into the new union code.
        Index.ResolveCode(from).Should().Be(to);
        Index.InUseTitleCodes().Select(t => t.Code).Should().NotContain(from).And.Contain(to);
        Index.AllSupersessions().Should().NotContain(s => s.ToTitle.Split(' ', StringSplitOptions.None).Contains("GF"));
        Index.AmbiguousSupersessions().Should().BeEmpty();
    }

    [Fact]
    public void A_grandfathered_code_with_no_new_code_beside_it_is_left_alone()
    {
        // BEH HEALTH PSYCH PROFL 4 HX GF is on payroll and the only code for its title.
        Index.IsSuperseded("006377").Should().BeFalse();
        Index.InUseTitleCodes().Select(t => t.Code).Should().Contain("006377");
    }
}
