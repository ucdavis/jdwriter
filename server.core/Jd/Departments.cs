using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Ingest;

namespace Server.Core.Jd;

/// <summary>
/// The departments an author can pick from as they type (decided 2026-12-07), so the same
/// department is written the same way every time ("Plant Pathology", never "Plant Path").
///
/// The list learns (decided 2026-12-08): it is read from the database, so it holds every department
/// any JD names — HRTMS exports, Classify submissions, imported and finished JDs — and every
/// department an author typed on a JD they finished (Ready). Nothing to maintain: a new department
/// appears for everyone once one finished JD carries it.
///
/// Drafts don't teach it (decided 2026-12-09): the list is shown to every author, and a draft is
/// private and unchecked. A name that holds a personal detail (<see cref="Ingest.PersonalInfo"/>) is
/// left out, and only the most used typed names are compared, because the comparison is quadratic.
///
/// Each department carries its UCPath code where one is known (decided 2026-12-10): a code is one
/// department however its name is spelled, so it is the first thing the list merges on, and the
/// build fills one field from the other.
///
/// UCPath writes names in capitals and abbreviated ("ENTOMOLOGY/NEMATOLOGY"), and authors sometimes
/// type all lower case; both are offered in readable case. Before a name is added it is compared
/// with the names already listed (<see cref="Same"/>), the way job titles are matched, so "Dept. of
/// Plant Patholgy" typed once beside "PLANT PATHOLOGY" doesn't become a second entry. An author may
/// still type a department the list doesn't have.
/// </summary>
/// <summary>A department to pick: its name, and its UCPath code when one is known ("" otherwise).</summary>
public sealed record DepartmentOption(string Name, string Code);

public static partial class Departments
{
    /// <summary>Abbreviations that stay in capitals.</summary>
    private static readonly HashSet<string> Acronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "UC", "UCD", "CAES", "CA&ES", "DISSC", "BFTV", "CPE", "CRESS", "VPD", "VM", "AB540", "OR", "SAC",
        "IT", "HR", "IET", "ITS", "CLAS", "LAWR", "MPS", "DSS",
    };

    /// <summary>Joining words, lower case unless they open the name.</summary>
    private static readonly HashSet<string> Minor = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "of", "for", "the", "in", "on", "at", "by", "to",
    };

    [GeneratedRegex(@"[A-Za-z0-9&']+|[^A-Za-z0-9&']+")]
    private static partial Regex Pieces();

    /// <summary>Department abbreviations, expanded so "Agr &amp; Env Sci" and "Agricultural and Environmental Sciences" agree.</summary>
    private static readonly Dictionary<string, string> Expansions = new(StringComparer.Ordinal)
    {
        ["ag"] = "agricultural", ["agr"] = "agricultural", ["agri"] = "agricultural", ["agric"] = "agricultural",
        ["env"] = "environmental", ["envr"] = "environmental", ["environ"] = "environmental",
        ["sci"] = "science", ["scis"] = "science",
        ["ctr"] = "center", ["cntr"] = "center", ["cntrs"] = "center", ["centre"] = "center",
        ["inst"] = "institute", ["ed"] = "education", ["educ"] = "education",
        ["med"] = "medicine", ["int"] = "internal", ["intl"] = "international", ["genl"] = "general",
        ["dis"] = "disease", ["anat"] = "anatomy", ["biol"] = "biology", ["bio"] = "biology",
        ["behav"] = "behavioral", ["biochem"] = "biochemistry", ["mol"] = "molecular",
        ["trans"] = "translational", ["clin"] = "clinical", ["hem"] = "hematology", ["onc"] = "oncology",
        ["imm"] = "immunology", ["immun"] = "immunology", ["opp"] = "opportunity",
        ["prog"] = "program", ["prg"] = "program", ["prgm"] = "program", ["pgm"] = "program",
        ["admin"] = "administration", ["adm"] = "administration", ["vet"] = "veterinary",
        ["vm"] = "veterinary medicine", ["ofc"] = "office", ["svc"] = "service", ["svcs"] = "service",
        ["econ"] = "economics", ["tech"] = "technology", ["univ"] = "university", ["dev"] = "development",
        ["eng"] = "engineering", ["engr"] = "engineering", ["engg"] = "engineering", ["res"] = "research",
        ["mgmt"] = "management", ["hlth"] = "health", ["nutr"] = "nutrition",
    };

    /// <summary>Words that don't tell one department from another: "Dept. of Plant Pathology" is "Plant Pathology".</summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "and", "of", "for", "the", "in", "on", "at", "by", "to", "a", "an", "department", "dept", "dpt",
    };

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parenthesized();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonWord();

    /// <summary>
    /// Every department, once, with its UCPath code where one is known (decided 2026-12-10): the
    /// build fills the code from the department picked, and the department from a code typed.
    /// </summary>
    public static async Task<List<DepartmentOption>> ListAsync(AppDbContext db, CancellationToken ct = default)
    {
        var corpus = await db.JobDescriptions
            .Where(j => j.DepartmentName != "")
            .GroupBy(j => new { j.DepartmentName, j.DepartmentCode })
            .Select(g => new { g.Key.DepartmentName, g.Key.DepartmentCode, Count = g.Count() })
            .ToListAsync(ct);

        var typed = await db.AuthoredJds
            .Where(j => j.Department != "" && j.Status == AuthoredJdStatus.Ready)
            .GroupBy(j => new { j.Department, j.DepartmentCode })
            .Select(g => new { g.Key.Department, g.Key.DepartmentCode, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .Take(MaxTyped)
            .ToListAsync(ct);

        return MergeWithCodes(
            corpus.Where(c => !Personal(c.DepartmentName)).Select(c => (c.DepartmentName, c.DepartmentCode ?? "", c.Count)),
            typed.Where(t => !Personal(t.Department)).Select(t => (t.Department, t.DepartmentCode ?? "", t.Count)));
    }

    /// <summary>
    /// One entry per department. A code is one department however its name is spelled, so names
    /// that share a code become one entry: the corpus's (UCPath's) spelling, else the most used one
    /// authors typed. Names with no code are merged by name (<see cref="Merge"/>), and dropped when
    /// they are the same department as one with a code. Two codes stay two departments.
    /// </summary>
    public static List<DepartmentOption> MergeWithCodes(
        IEnumerable<(string Name, string Code, int Count)> corpus, IEnumerable<(string Name, string Code, int Count)> typed)
    {
        var all = corpus.Select(c => (c.Name, Code: c.Code.Trim(), c.Count, FromCorpus: true))
            .Concat(typed.Select(t => (t.Name, Code: t.Code.Trim(), t.Count, FromCorpus: false)))
            .ToList();

        var kept = new List<(DepartmentOption Option, List<string> Words)>();
        foreach (var byCode in all.Where(a => a.Code.Length > 0).GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase))
        {
            var spellings = byCode
                .GroupBy(a => (a.Name, a.FromCorpus))
                .Select(g => (g.Key.Name, g.Key.FromCorpus, Count: g.Sum(a => a.Count)))
                .Select(a => (Readable: Readable(a.Name), a.FromCorpus, a.Count))
                .Where(a => a.Readable.Length > 0)
                .OrderByDescending(a => a.FromCorpus)
                .ThenByDescending(a => a.Count)
                // A tie goes to the fuller spelling: "Plant Sciences" over "Plant Sci".
                .ThenByDescending(a => a.Readable.Length)
                .ThenBy(a => a.Readable, StringComparer.Ordinal)
                .ToList();
            if (spellings.Count == 0)
            {
                continue;
            }

            var name = spellings[0].Readable;
            kept.Add((new DepartmentOption(name, byCode.Key), Words(name)));
        }

        var uncoded = Merge(
            all.Where(a => a.Code.Length == 0 && a.FromCorpus).Select(a => (a.Name, a.Count)),
            all.Where(a => a.Code.Length == 0 && !a.FromCorpus).Select(a => (a.Name, a.Count)));
        foreach (var name in uncoded)
        {
            var words = Words(name);
            if (!kept.Any(k => Same(k.Words, words)))
            {
                kept.Add((new DepartmentOption(name, ""), words));
            }
        }

        return
        [
            .. kept.Select(k => k.Option)
                .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.Code, StringComparer.Ordinal),
        ];
    }

    /// <summary>Typed names compared at most: about 25 ms of comparing, where hundreds are expected.</summary>
    private const int MaxTyped = 500;

    private static bool Personal(string name) => PersonalInfo.Remove(name).Removed > 0;

    /// <summary>
    /// One entry per department. A name that is the same department as one already listed
    /// (<see cref="Same"/>) is not added again, so a typo or an abbreviation an author typed doesn't
    /// become a second entry. The spelling kept is the corpus's (UCPath's) over an author's, and the
    /// most used of either.
    /// </summary>
    public static List<string> Merge(IEnumerable<(string Name, int Count)> corpus, IEnumerable<(string Name, int Count)> typed)
    {
        var candidates = corpus.OrderByDescending(c => c.Count).ThenBy(c => c.Name, StringComparer.Ordinal)
            .Concat(typed.OrderByDescending(t => t.Count).ThenBy(t => t.Name, StringComparer.Ordinal));

        var kept = new List<(string Name, List<string> Words)>();
        foreach (var (name, _) in candidates)
        {
            var readable = Readable(name);
            var words = Words(readable);
            if (words.Count == 0 || kept.Any(k => Same(k.Words, words)))
            {
                continue;
            }

            kept.Add((readable, words));
        }

        return kept.Select(k => k.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The same department, written two ways? Compared as the way job titles are
    /// (<see cref="Titles.TitleNormalizer"/>): case, punctuation, word order, joining words, plurals and
    /// abbreviations don't count. Beyond that, one word may carry a one-letter typo ("Patholgy",
    /// "Entomolgoy") when it is five letters or longer and has no digits. Two words differing, or a
    /// bigger difference in one ("Neurology", "Urology"), is a different department.
    /// </summary>
    public static bool Same(string a, string b) => Same(Words(Readable(a)), Words(Readable(b)));

    /// <summary><see cref="Same(string, string)"/> on names already split into <see cref="Words"/>.</summary>
    public static bool Same(List<string> a, List<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return false;
        }

        var onlyA = new List<string>(a);
        var onlyB = new List<string>();
        foreach (var word in b)
        {
            if (!onlyA.Remove(word))
            {
                onlyB.Add(word);
            }
        }

        if (onlyA.Count == 0 && onlyB.Count == 0)
        {
            return true;
        }

        if (onlyA.Count != 1 || onlyB.Count != 1)
        {
            return false;
        }

        var x = onlyA[0];
        var y = onlyB[0];
        return x.Length >= 5 && y.Length >= 5
            && !x.Any(char.IsDigit) && !y.Any(char.IsDigit)
            && OneEditApart(x, y);
    }

    /// <summary>"AGR &amp; ENV SCI DEAN'S OFFICE" → agricultural, environmental, science, dean, office.</summary>
    public static List<string> Words(string name)
    {
        var lowered = name.ToLowerInvariant()
            .Replace("ca&es", "caes", StringComparison.Ordinal)
            .Replace("'", "", StringComparison.Ordinal)
            .Replace("\u2019", "", StringComparison.Ordinal);
        var plain = NonWord().Replace(Parenthesized().Replace(lowered, " "), " ");

        var words = new List<string>();
        foreach (var raw in plain.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Ignored.Contains(raw))
            {
                continue;
            }

            var expanded = Expansions.TryGetValue(raw, out var full) ? full : raw;
            foreach (var word in expanded.Split(' '))
            {
                words.Add(Singular(word));
            }
        }

        return words;
    }

    /// <summary>"Sciences" and "Science" agree; "Business" and "Status" keep their s.</summary>
    private static string Singular(string w) =>
        w.Length >= 4 && w.EndsWith('s')
        && !(w.EndsWith("ss", StringComparison.Ordinal) || w.EndsWith("us", StringComparison.Ordinal) || w.EndsWith("is", StringComparison.Ordinal))
            ? w[..^1]
            : w;

    /// <summary>One letter added, dropped, changed, or two neighbours swapped.</summary>
    private static bool OneEditApart(string x, string y)
    {
        if (x == y)
        {
            return true;
        }

        if (Math.Abs(x.Length - y.Length) > 1)
        {
            return false;
        }

        var i = 0;
        while (i < x.Length && i < y.Length && x[i] == y[i])
        {
            i++;
        }

        if (x.Length == y.Length)
        {
            // changed: the rest agrees after one letter; swapped: two neighbours trade places.
            return x[(i + 1)..] == y[(i + 1)..]
                || (i + 1 < x.Length && x[i] == y[i + 1] && x[i + 1] == y[i] && x[(i + 2)..] == y[(i + 2)..]);
        }

        var longer = x.Length > y.Length ? x : y;
        var shorter = x.Length > y.Length ? y : x;
        return longer[(i + 1)..] == shorter[i..];
    }

    /// <summary>
    /// "ENTOMOLOGY/NEMATOLOGY" → "Entomology/Nematology"; "CTR HEALTH POLICY AND RESEARCH" →
    /// "Ctr Health Policy and Research"; "plant pathology" → "Plant Pathology". A name already in
    /// mixed case is kept as written. Not a name at all ("#N/A") is empty.
    /// </summary>
    public static string Readable(string name)
    {
        var trimmed = name.Trim();
        if (!trimmed.Any(char.IsLetter) || trimmed.Equals("#N/A", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        if (trimmed.Any(char.IsLower) && trimmed.Any(char.IsUpper))
        {
            return trimmed;
        }

        var first = true;
        var parts = new List<string>();
        foreach (Match m in Pieces().Matches(trimmed))
        {
            var piece = m.Value;
            if (!char.IsLetterOrDigit(piece[0]) && piece[0] != '&')
            {
                parts.Add(piece);
                continue;
            }

            if (Acronyms.Contains(piece) || IsJoinedAcronym(piece))
            {
                parts.Add(piece.ToUpperInvariant());
            }
            else if (!first && Minor.Contains(piece))
            {
                parts.Add(piece.ToLowerInvariant());
            }
            else
            {
                parts.Add(char.ToUpperInvariant(piece[0]) + piece[1..].ToLowerInvariant());
            }

            first = false;
        }

        return string.Concat(parts);
    }

    /// <summary>"CA&amp;ES": letters joined by an ampersand, not "&amp;" standing alone.</summary>
    private static bool IsJoinedAcronym(string piece)
    {
        var at = piece.IndexOf('&');
        return at > 0 && at < piece.Length - 1;
    }
}
