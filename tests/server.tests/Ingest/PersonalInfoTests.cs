using FluentAssertions;
using Server.Core.Ingest;

namespace Server.Tests.Ingest;

/// <summary>
/// Personal details are removed before a description reaches the AI or the database. Every name,
/// ID and address below is invented.
/// </summary>
public class PersonalInfoTests
{
    private static string Clean(string text) => PersonalInfo.Remove(text).Text;

    [Theory]
    [InlineData("Employee Name: Jane Q. Doe", "Employee Name: [removed]")]
    [InlineData("Incumbent: Jordan Example", "Incumbent: [removed]")]
    [InlineData("Current Incumbent:  Pat Sample  ", "Current Incumbent:  [removed]  ")]
    [InlineData("Prepared by: Alex Placeholder, HR", "Prepared by: [removed]")]
    [InlineData("Employee ID: 10123456", "Employee ID: [removed]")]
    [InlineData("Empl ID: 10999999", "Empl ID: [removed]")]
    [InlineData("Hiring Manager Name: Sam Fictional", "Hiring Manager Name: [removed]")]
    [InlineData("Employee Name\tJane Doe\tDepartment\tPlant Sciences", "Employee Name\t[removed]\tDepartment\tPlant Sciences")]
    [InlineData("Employee Name | Jane Doe | Division | CA&ES", "Employee Name | [removed] | Division | CA&ES")]
    public void A_labelled_person_or_id_is_removed(string input, string expected) =>
        Clean(input).Should().Be(expected);

    [Fact]
    public void A_label_alone_takes_its_value_from_the_next_line()
    {
        // How a Word table's cells arrive: each cell its own paragraph.
        Clean("Employee Name:\n\nJane Doe\n\nWorking Title:\n\nProgrammer 4")
            .Should().Be("Employee Name:\n\n[removed]\n\nWorking Title:\n\nProgrammer 4");
    }

    [Theory]
    [InlineData("Reports to: Jane Doe, Director of Finance", "Reports to: [removed], Director of Finance")]
    [InlineData("Supervisor: J. Smith-Lee", "Supervisor: [removed]")]
    [InlineData("PI: Morgan Testcase (Plant Pathology)", "PI: [removed] (Plant Pathology)")]
    public void A_name_leading_a_supervisor_field_is_removed_and_the_role_kept(string input, string expected) =>
        Clean(input).Should().Be(expected);

    [Theory]
    [InlineData("Reports to: Department Chair")]
    [InlineData("Supervisor: Associate Director, Operations")]
    [InlineData("Reports To UCPath Position Number:\t40912345")]
    [InlineData("Reports to: 40912345")]
    [InlineData("Department Name:\tPlant Sciences")]
    [InlineData("Division Name:\tCollege of Agricultural and Environmental Sciences")]
    [InlineData("UCPath Position Number:\t40923456")]
    [InlineData("Working Title: Programmer 4")]
    [InlineData("Coordinates events at the Mondavi Center and Walker Hall with Facilities Management.")]
    [InlineData("Manages a budget of $10,500,000 across 12 accounts; 40% time.")]
    [InlineData("Supervises 3 staff. Works 8:00-5:00, Monday-Friday.")]
    public void Roles_positions_departments_places_and_numbers_are_kept(string input)
    {
        var result = PersonalInfo.Remove(input);
        result.Text.Should().Be(input);
        result.Removed.Should().Be(0);
    }

    [Theory]
    [InlineData("Questions to jdoe@ucdavis.edu.", "Questions to [removed].")]
    [InlineData("Call (530) 555-0142 or 530-555-0142.", "Call [removed] or [removed].")]
    [InlineData("SSN 123-45-6789 on file", "SSN [removed] on file")]
    [InlineData("Employee 10234567 transferred", "Employee [removed] transferred")]
    public void Emails_phones_ssns_and_employee_ids_are_removed_anywhere(string input, string expected) =>
        Clean(input).Should().Be(expected);

    [Theory]
    [InlineData("Send your application to Jane Doe at: jdoe@example.edu", "Send your application to [removed] at: [removed]")]
    [InlineData("Please contact Jordan Del Castillo at jdc@example.edu.", "Please contact [removed] at [removed].")]
    [InlineData("Questions: Pat Sample (psample@example.edu)", "Questions: [removed] ([removed])")]
    [InlineData("Contact Human Resources at hr@example.edu.", "Contact Human Resources at [removed].")]
    public void A_name_written_before_an_email_goes_with_it(string input, string expected) =>
        Clean(input).Should().Be(expected);

    [Fact]
    public void Names_inside_sentences_are_left_alone_by_design()
    {
        // A pattern cannot tell a person from a building or a program, so prose is not touched.
        const string prose = "Works closely with Jane Doe in the Robert Mondavi Institute.";
        Clean(prose).Should().Be(prose);
    }

    [Fact]
    public void It_counts_what_it_removed_and_is_idempotent()
    {
        var once = PersonalInfo.Remove("Employee Name: Jane Doe\nEmail: jdoe@example.edu\nPhone: 530-555-0100");
        once.Removed.Should().Be(3);

        var twice = PersonalInfo.Remove(once.Text);
        twice.Text.Should().Be(once.Text);
        twice.Removed.Should().Be(0);
    }

    [Fact]
    public void A_long_run_of_tabs_takes_linear_time()
    {
        // On the backtracking engine this took about 20 s (quadratic: the extractor's 400,000-character
        // cap would take about half an hour); linear, it takes milliseconds. The bound is loose on
        // purpose: the gap it separates is three orders of magnitude.
        var input = new string('\t', 40_000) + "Employee Name: Jane Doe";
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = PersonalInfo.Remove(input);

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        result.Text.Should().EndWith("Employee Name: [removed]");
    }

    [Fact]
    public void An_hrtms_export_keeps_its_position_numbers()
    {
        const string html = "<tr><td>UCPath Position Number</td><td>40912345</td></tr>"
                            + "<tr><td>Reports To UCPath Position Number</td><td>40954321</td></tr>";
        Clean(html).Should().Be(html);
    }
}
