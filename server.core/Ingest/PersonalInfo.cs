using System.Text.RegularExpressions;

namespace Server.Core.Ingest;

/// <summary>Text with personal details removed, and how many were.</summary>
public sealed record Redacted(string Text, int Removed);

/// <summary>
/// Removes personal details from a job description before it reaches the AI or the database
/// (decided 2026-11-30). Deterministic code, never a model: what it finds, it finds the same way
/// every time, and the text never leaves the app to be checked.
///
/// It removes what can be found SYSTEMATICALLY:
///   - the value of a labelled field that names a person or an employee ID — "Employee Name: …",
///     "Incumbent: …", "Prepared by: …", "Employee ID: …" — on the same line, in the next table
///     cell, or on the next line when the label stands alone;
///   - a person's name at the start of a supervisor, manager or reports-to field ("Reports to:
///     Jane Doe, Director" keeps ", Director"), but never a role ("Reports to: Department Chair");
///   - a person's name written just before an email address ("contact Jane Doe at …");
///   - email addresses, phone numbers, Social Security numbers, and UCPath employee IDs (eight
///     digits starting 10).
///
/// It deliberately does NOT look for names inside sentences. "Coordinates with Jane Doe" is
/// indistinguishable by pattern from "Coordinates with Mondavi Center", so a name detector would
/// either miss names or remove buildings, programs and places. The page asks authors to leave
/// names out; this catches what comes in through forms and headers.
///
/// Position numbers are KEPT: they are part of the JD process (an HRTMS export's own position,
/// its reports-to position) and identify a position, not a person. They start with 4, which is
/// what keeps the employee-ID pattern off them.
/// </summary>
public static partial class PersonalInfo
{
    public const string Marker = "[removed]";

    /// <summary>Labels whose whole value is a person or an employee identifier.</summary>
    private const string PersonLabels =
        @"(?:employee|employee'?s|incumbent'?s?|current incumbent|employee full|full|incumbent full)\s+name"
        + @"|name of (?:employee|incumbent)|employee|incumbent|current incumbent"
        + @"|(?:prepared|completed|submitted|written|requested|reviewed|approved)\s+by"
        + @"|contact(?:\s+(?:name|person))?|(?:employee\s+|supervisor\s+|manager\s+)?signature|signed"
        + @"|(?:hiring\s+manager|supervisor|manager|department\s+head)'?s?\s+name"
        + @"|employee\s*(?:id|#|no\.?|number)(?:\s+number)?|empl\s*id|emplid|emp\s*id|eid|student\s+id"
        + @"|ucpath\s+(?:employee\s+)?id|ssn|social\s+security(?:\s+number)?";

    /// <summary>Labels that may hold a person or a role: only a leading name is removed.</summary>
    private const string RoleLabels =
        @"(?:direct\s+|immediate\s+)?supervisor|manager|hiring\s+manager|reports\s+to|supervisor\s*/\s*manager"
        + @"|department\s+head|principal\s+investigator|pi";

    // PersonField and RoleField run on the NonBacktracking engine: every tab in a run is a possible
    // start, and from each one the backtracking engine scanned the rest of the run for a label, so a
    // long run of tabs (a blank table, or a crafted upload) took quadratic time — 40,000 tabs, 18 s;
    // 400,000 (the extractor's cap), about half an hour. NonBacktracking is linear and finds the same
    // matches; it was checked against the old engine on the corpus and 300,000 generated inputs.
    // These two patterns must therefore stay free of lookarounds, backreferences and atomic groups.

    /// <summary>"Label: value" at the start of a line or cell. Separators: colon, tab, " | " (spreadsheets).</summary>
    [GeneratedRegex(
        @"(?<lead>^|\t|\|\s)(?<label>[ \t]*(?:" + PersonLabels + @")[ \t]*)(?<sep>:[ \t]*|\t+|[ \t]+\|[ \t]+)(?<value>[^\t\n|]*)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex PersonField();

    [GeneratedRegex(
        @"(?<lead>^|\t|\|\s)(?<label>[ \t]*(?:" + RoleLabels + @")[ \t]*)(?<sep>:[ \t]*|\t+|[ \t]+\|[ \t]+)(?<value>[^\t\n|]*)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex RoleField();

    /// <summary>A person label alone on its line, its value on the next ("Employee Name" in one table cell, the name in the next).</summary>
    [GeneratedRegex(@"^[ \t]*(?:" + PersonLabels + @")[ \t]*:?[ \t]*$", RegexOptions.IgnoreCase)]
    private static partial Regex PersonLabelAlone();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    /// <summary>
    /// A name written just before an email address — "contact Jane Doe at jdoe@…", "Jane Doe
    /// (jdoe@…)". Checked with <see cref="LooksLikeName"/>, so "Human Resources at hr@…" stays.
    /// </summary>
    [GeneratedRegex(@"(?<name>(?:[A-Z][A-Za-z'’.-]*[ \t]+){1,3}[A-Z][A-Za-z'’-]*)(?<link>[ \t]*(?:,[ \t]*|[ \t]at[ \t]*:?[ \t]*|\(|<|-[ \t]*|:[ \t]*))(?=[A-Za-z0-9._%+-]+@)")]
    private static partial Regex NameBeforeEmail();

    [GeneratedRegex(@"(?<![\d$.])(?:\+?1[ .-]?)?(?:\(\d{3}\)\s?|\d{3}[ .-])\d{3}[ .-]\d{4}(?!\d|\.\d)")]
    private static partial Regex Phone();

    [GeneratedRegex(@"(?<![\d$.-])\d{3}-\d{2}-\d{4}(?![\d-])")]
    private static partial Regex Ssn();

    /// <summary>A UCPath employee ID: eight digits starting 10. Position numbers start with 4.</summary>
    [GeneratedRegex(@"(?<![\d$.,])10\d{6}(?![\d.,])")]
    private static partial Regex EmployeeId();

    /// <summary>The value's leading part, before a comma, slash, parenthesis or spaced dash (names may be hyphenated).</summary>
    [GeneratedRegex(@"^(?<name>.+?)(?<rest>\s*(?:[,(/–—]|\s-\s).*)?$")]
    private static partial Regex LeadingSegment();

    [GeneratedRegex(@"^(?:[A-Z][A-Za-z'’-]*\.?|[A-Z]\.)$")]
    private static partial Regex NameWord();

    /// <summary>Words that make a value a role or a unit, not a person.</summary>
    private static readonly HashSet<string> RoleWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "director", "manager", "supervisor", "dean", "chair", "chairperson", "officer", "coordinator",
        "analyst", "department", "dept", "head", "lead", "chief", "assistant", "associate", "vice",
        "president", "chancellor", "provost", "specialist", "administrator", "position", "ucpath",
        "number", "the", "of", "and", "for", "to", "in", "executive", "senior", "sr", "principal",
        "faculty", "staff", "professor", "investigator", "program", "unit", "center", "office",
        "division", "college", "school", "lab", "laboratory", "team", "group", "operations", "services",
        "research", "business", "academic", "administrative", "student", "affairs", "hr", "msp",
        "human", "resources", "recruitment", "payroll", "help", "desk", "email", "contact", "please",
        "send", "apply", "questions", "submit", "call", "at", "or", "mail", "attn", "attention",
        "ppsm", "cao", "cfo", "pi", "tbd", "vacant", "none", "n/a", "na", "see", "above", "below",
    };

    /// <summary>What to tell the author when something was removed.</summary>
    public static string Note(int removed) =>
        $"Removed {removed} personal detail{(removed == 1 ? "" : "s")} (names, IDs, emails or phone numbers), "
        + "shown as [removed].";

    /// <summary>Remove the personal details this class can find. Idempotent.</summary>
    public static Redacted Remove(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new Redacted(text ?? "", 0);
        }

        var removed = 0;
        var t = text;

        t = PersonField().Replace(t, m =>
        {
            var value = m.Groups["value"].Value;
            var trimmed = value.Trim();
            if (trimmed.Length == 0 || trimmed == Marker)
            {
                return m.Value;
            }

            removed++;
            return m.Groups["lead"].Value + m.Groups["label"].Value + m.Groups["sep"].Value + Marker
                   + value[value.TrimEnd().Length..];
        });

        t = RoleField().Replace(t, m =>
        {
            var value = m.Groups["value"].Value;
            var lead = LeadingSegment().Match(value.TrimEnd());
            if (!lead.Success || !LooksLikeName(lead.Groups["name"].Value))
            {
                return m.Value;
            }

            removed++;
            return m.Groups["lead"].Value + m.Groups["label"].Value + m.Groups["sep"].Value + Marker
                   + lead.Groups["rest"].Value + value[value.TrimEnd().Length..];
        });

        t = RemoveValuesOnNextLine(t, ref removed);

        t = NameBeforeEmail().Replace(t, m =>
        {
            // The match can start mid-sentence ("Send To Jane Doe at"): keep the longest tail that
            // is a name, or nothing when no tail is.
            var words = m.Groups["name"].Value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            for (var skip = 0; skip < words.Length - 1; skip++)
            {
                if (LooksLikeName(string.Join(' ', words[skip..])))
                {
                    removed++;
                    var kept = string.Join(' ', words[..skip]);
                    return (kept.Length > 0 ? kept + " " : "") + Marker + m.Groups["link"].Value;
                }
            }

            return m.Value;
        });

        foreach (var pattern in new[] { Email(), Ssn(), Phone(), EmployeeId() })
        {
            t = pattern.Replace(t, _ =>
            {
                removed++;
                return Marker;
            });
        }

        return new Redacted(t, removed);
    }

    /// <summary>
    /// A person label alone on its line takes the next non-blank line as its value — a Word table's
    /// cells arrive as separate paragraphs. Only a short line that is not itself a label is taken.
    /// </summary>
    private static string RemoveValuesOnNextLine(string text, ref int removed)
    {
        var lines = text.Split('\n');
        var changed = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!PersonLabelAlone().IsMatch(lines[i]))
            {
                continue;
            }

            var j = i + 1;
            while (j < lines.Length && lines[j].Trim().Length == 0)
            {
                j++;
            }

            if (j >= lines.Length)
            {
                break;
            }

            var next = lines[j].Trim();
            if (next == Marker || next.Length > 80 || next.Contains(':') || PersonLabelAlone().IsMatch(next))
            {
                continue;
            }

            lines[j] = lines[j].Replace(next, Marker, StringComparison.Ordinal);
            removed++;
            changed = true;
        }

        return changed ? string.Join('\n', lines) : text;
    }

    /// <summary>Two to four capitalized words, none of them a role or unit word: "Jane Doe", "J. A. Smith-Lee".</summary>
    internal static bool LooksLikeName(string segment)
    {
        var words = segment.Split([' ', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || words.Length > 4)
        {
            return false;
        }

        return words.All(w => NameWord().IsMatch(w) && !RoleWords.Contains(w.TrimEnd('.')))
               && words.Any(w => w.TrimEnd('.').Length >= 2);
    }
}
