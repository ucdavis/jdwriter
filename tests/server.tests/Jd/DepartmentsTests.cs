using FluentAssertions;
using Server.Core.Domain;
using Server.Core.Jd;

namespace Server.Tests.Jd;

/// <summary>
/// Departments offered as an author types: every department a JD names or an author typed on a
/// saved JD, in readable case, once each however it was written.
/// </summary>
public class DepartmentsTests
{
    [Theory]
    [InlineData("PLANT SCIENCES", "Plant Sciences")]
    [InlineData("ENTOMOLOGY/NEMATOLOGY", "Entomology/Nematology")]
    [InlineData("CTR HEALTH POLICY AND RESEARCH", "Ctr Health Policy and Research")]
    [InlineData("AGR & ENV SCI DEANS OFFICE", "Agr & Env Sci Deans Office")]
    [InlineData("MED:DEAN'S OFFICE", "Med:Dean's Office")]
    [InlineData("MED:INT MED CARDIOLOGY (SAC)", "Med:Int Med Cardiology (SAC)")]
    [InlineData("VM: WILDLIFE HEALTH CENTER", "VM: Wildlife Health Center")]
    [InlineData("CAES DISSC", "CAES DISSC")]
    [InlineData("SCHOOL OF LAW-DEANS OFFICE", "School of Law-Deans Office")]
    [InlineData("UC CALFRESH NUTRITION ED PROG", "UC Calfresh Nutrition Ed Prog")]
    [InlineData("Plant Pathology", "Plant Pathology")]
    [InlineData("plant pathology", "Plant Pathology")]
    [InlineData("#N/A", "")]
    [InlineData("  ", "")]
    public void A_ucpath_name_reads_in_ordinary_case(string ucpath, string readable) =>
        Departments.Readable(ucpath).Should().Be(readable);

    [Fact]
    public async Task The_list_is_the_corpus_departments_once_each_in_order()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        foreach (var (file, dept) in new[]
                 {
                     ("a", "PLANT SCIENCES"), ("b", "PLANT SCIENCES"), ("c", "Plant Sciences"),
                     ("d", "ANIMAL SCIENCE"), ("e", "#N/A"), ("f", ""),
                 })
        {
            db.JobDescriptions.Add(new JobDescription { SourceFile = file, UcJobCode = "009605", DepartmentName = dept });
        }

        await db.SaveChangesAsync();

        (await Departments.ListAsync(db)).Select(d => d.Name).Should().Equal("Animal Science", "Plant Sciences");
    }

    [Theory]
    [InlineData("PLANT PATHOLOGY", "Plant Pathology")]
    [InlineData("PLANT PATHOLOGY", "Department of Plant Pathology")]
    [InlineData("PLANT PATHOLOGY", "Plant Patholgy")]
    [InlineData("ENTOMOLOGY/NEMATOLOGY", "Entomology and Nematology")]
    [InlineData("ENTOMOLOGY/NEMATOLOGY", "Dept. of Entomolgoy & Nematology")]
    [InlineData("AGR & ENV SCI DEANS OFFICE", "Agricultural and Environmental Sciences Dean's Office")]
    [InlineData("AG & RESOURCE ECONOMICS", "Agricultural and Resource Economics")]
    [InlineData("PLANT SCIENCES", "Plant Science")]
    [InlineData("CTR HEALTH POLICY AND RESEARCH", "Center for Health Policy and Research")]
    [InlineData("MED:INT MED CARDIOLOGY (SAC)", "Med: Internal Medicine Cardiology")]
    [InlineData("VM: WILDLIFE HEALTH CENTER", "Vet Med Wildlife Health Center")]
    [InlineData("SCHOOL OF LAW-DEANS OFFICE", "Deans Office, School of Law")]
    [InlineData("CAES DISSC", "CA&ES DISSC")]
    public void Two_spellings_of_one_department_are_the_same(string a, string b) =>
        Departments.Same(a, b).Should().BeTrue();

    [Theory]
    [InlineData("MED:NEUROLOGY", "MED:UROLOGY")]
    [InlineData("PLANT PATHOLOGY", "PLANT SCIENCES")]
    [InlineData("ANIMAL SCIENCE", "FOOD SCIENCE & TECHNOLOGY")]
    [InlineData("ENVIRONMENTAL TOXICOLOGY", "ENVIRONMENTAL SCIENCE & POLICY")]
    [InlineData("MED:DERMATOLOGY", "DERMATOLOGY")]
    [InlineData("CLUSTER 1", "CLUSTER 2")]
    [InlineData("VM: DEANS OFFICE", "MED:DEAN'S OFFICE")]
    [InlineData("#N/A", "#N/A")]
    public void Different_departments_are_not_the_same(string a, string b) =>
        Departments.Same(a, b).Should().BeFalse();

    [Fact]
    public void Every_department_the_corpus_names_today_stays_its_own_entry()
    {
        // The UCPath department names in the corpus on 2026-12-08 (names only, no JD data). None may
        // be mistaken for another, or a real department would vanish from the list.
        string[] corpus =
        [
            "AB540 STUDENT RESOURCE CENTER", "ACADEMIC AFFAIRS", "AG & RESOURCE ECONOMICS", "AGR & ENV SCI DEANS OFFICE",
            "ANIMAL SCIENCE", "ARTS ADMINISTRATIVE GROUP", "BFTV ADMIN", "BIOLOGICAL & AG ENGINEERING", "CAES DISSC",
            "CLUSTER FIVE", "CNTRS FOR OPP SCHOLAR SUCCESS", "COASTAL & MARINE SCIENCE INST", "CONTINUING & PROFESSIONAL ED.",
            "CPE HUMAN SERVICES", "CRESS DEPARTMENT", "CTR HEALTH POLICY AND RESEARCH", "EDUCATION", "ENERGY EFFICIENCY CENTER",
            "ENGINEERING DEANS OFFICE", "ENTOMOLOGY/NEMATOLOGY", "ENVIRONMENTAL SCIENCE & POLICY", "ENVIRONMENTAL TOXICOLOGY",
            "FOOD CHAIN ADMIN CLUSTER", "FOOD SCIENCE & TECHNOLOGY", "FOUNDATION PLANT SERVICES", "GLOBAL AFFAIRS VPD OFFICE",
            "GRADUATE DIVISION", "HUMAN ECOLOGY", "IMAGINING AMERICA", "INST OF TRANSPORTATION STUDIES",
            "LAND AIR & WATER RESOURCES", "MED:ACADEMIC PERSONNEL", "MED:BIOCHEM & MOLECULAR MED", "MED:CANCER CENTER",
            "MED:CELL BIOLOGY & HUMAN ANAT", "MED:CLIN & TRANS SCIENCE CTR", "MED:DEAN'S OFFICE", "MED:DERMATOLOGY",
            "MED:EMERGENCY MEDICINE", "MED:HEALTH EQUITY BY DESIGN", "MED:INT MED - GASTROENTEROLOGY",
            "MED:INT MED - GENL MEDICINE", "MED:INT MED CARDIOLOGY (SAC)", "MED:INT MED HEM/ONC", "MED:INT MED INFECTIOUS DIS",
            "MED:INTERNAL MEDICINE", "MED:MEDICAL MICROBIOLOGY & IMM", "MED:NEUROLOGICAL SURGERY", "MED:NEUROLOGY",
            "MED:OBSTETRICS & GYNECOLOGY", "MED:ORTHOPAEDIC SURGERY", "MED:PEDIATRICS", "MED:PHARMACOLOGY",
            "MED:PHYSIOLOGY & MEMBRANE BIOL", "MED:PSYCHIATRY & BEHAV SCI", "MED:PUBLIC HEALTH SCIENCES", "MED:RADIOLOGY",
            "MED:STEM CELL RESEARCH PROGRAM", "MED:SURGERY", "MED:UROLOGIC SURGERY", "METRO CLUSTER", "OR MOUSE BIOLOGY PROGRAM",
            "PHOENIX", "PLANT PATHOLOGY", "PLANT SCIENCES", "PRIMATE CENTER", "SCHOOL OF LAW-DEANS OFFICE", "SCHOOL OF NURSING",
            "STUDENT ACADEMIC SUCCESS CTR", "SUMMER SESSION", "TRANSFER AND VETERANS SERVICES", "UC CALFRESH NUTRITION ED PROG",
            "UC CENTER SACRAMENTO", "UNDERGRADUATE EDUCATION", "UNDERGRADUATE RESEARCH CTR", "UNIVERSITY HONORS PROGRAM",
            "VET MED TEACHING HOSPITAL", "VITICULTURE & ENOLOGY", "VM: DEANS OFFICE", "VM: WILDLIFE HEALTH CENTER",
            "WESTERN COOLING EFFICIENCY CTR", "WILDLIFE & FISHERIES BIOLOGY",
        ];

        Departments.Merge(corpus.Select(c => (c, 1)), []).Should().HaveCount(corpus.Length);
    }

    [Fact]
    public async Task A_draft_or_a_name_with_a_personal_detail_does_not_teach_the_list()
    {
        // The list is shown to every author: a draft is private, and nothing personal is passed on.
        using var db = TestDbContextFactory.CreateInMemory();
        db.JobDescriptions.Add(new JobDescription { SourceFile = "a", UcJobCode = "009605", DepartmentName = "PLANT PATHOLOGY" });
        db.AuthoredJds.Add(new AuthoredJd { ClassProfileId = 1, Title = "Lab Ast 1", Department = "Entomology", Status = AuthoredJdStatus.Draft });
        db.AuthoredJds.Add(new AuthoredJd { ClassProfileId = 1, Title = "Lab Ast 1", Department = "Ask jdoe@example.edu", Status = AuthoredJdStatus.Ready });
        await db.SaveChangesAsync();

        (await Departments.ListAsync(db)).Select(d => d.Name).Should().Equal("Plant Pathology");
    }

    [Fact]
    public async Task A_department_typed_on_a_finished_jd_is_learned_unless_the_list_already_has_it()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        db.JobDescriptions.Add(new JobDescription { SourceFile = "a", UcJobCode = "009605", DepartmentName = "PLANT PATHOLOGY" });
        foreach (var typed in new[] { "Viticulture and Enology", "Viticulture and Enology", "plant pathology", "Dept. of Plant Patholgy", "Viticulture & Enology", "" })
        {
            db.AuthoredJds.Add(new AuthoredJd { ClassProfileId = 1, Title = "Lab Ast 1", Department = typed, Status = AuthoredJdStatus.Ready });
        }

        await db.SaveChangesAsync();

        (await Departments.ListAsync(db)).Select(d => d.Name).Should().Equal("Plant Pathology", "Viticulture and Enology");
    }

    [Fact]
    public void The_most_used_spelling_is_kept_and_the_corpus_beats_an_author()
    {
        Departments.Merge([("PLANT SCI", 1), ("PLANT SCIENCES", 40)], [("Plant Sciences Dept", 9)])
            .Should().Equal("Plant Sciences");
        Departments.Merge([], [("Wildlife Fisheries Biolgy", 1), ("Wildlife and Fisheries Biology", 3)])
            .Should().Equal("Wildlife and Fisheries Biology");
    }

    [Fact]
    public void One_code_is_one_department_however_its_name_is_spelled()
    {
        var list = Departments.MergeWithCodes(
            [("PLANT SCIENCES", "030003", 40), ("Plant Science Dept", "030003", 2), ("ANIMAL SCIENCE", "030045", 9)],
            [("Plnt Sciences (greenhouse)", "030003", 3), ("Entomology", "", 2), ("plant sciences", "", 1), ("New Unit", "039999", 1)]);

        list.Should().Equal(
            new DepartmentOption("Animal Science", "030045"),
            new DepartmentOption("Entomology", ""),
            new DepartmentOption("New Unit", "039999"),
            new DepartmentOption("Plant Sciences", "030003"));
    }

    [Fact]
    public void Two_codes_stay_two_departments()
    {
        var list = Departments.MergeWithCodes([("PLANT SCIENCES", "030003", 4), ("PLANT SCIENCES", "030004", 1)], []);

        list.Select(d => d.Code).Should().Equal("030003", "030004");
    }

    [Fact]
    public async Task The_list_carries_each_department_s_code()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        db.JobDescriptions.AddRange(
            new JobDescription { SourceFile = "a", DepartmentName = "PLANT SCIENCES", DepartmentCode = "030003" },
            new JobDescription { SourceFile = "b", DepartmentName = "PLANT SCI", DepartmentCode = "030003" });
        await db.SaveChangesAsync();

        (await Departments.ListAsync(db)).Should().Equal(new DepartmentOption("Plant Sciences", "030003"));
    }
}
