using Microsoft.EntityFrameworkCore;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Standards;

namespace Server.Core.Titles;

/// <summary>A union code that may replace a class.</summary>
public sealed class SuccessorSuggestion
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>On UC Davis payroll.</summary>
    public bool Active { get; set; }

    /// <summary>The titles are the same words, one abbreviated differently ("PSYCHIATRIC" / "PSYCHTRC").</summary>
    public bool SameTitle { get; set; }

    /// <summary>0–1: how alike the titles are, once abbreviations are expanded.</summary>
    public double Score { get; set; }

    /// <summary>Corpus JDs already filed under this code.</summary>
    public int Jds { get; set; }
}

/// <summary>A class that may have been moved into a union, and the union codes that may replace it.</summary>
public sealed class UnionSuccessorItem
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Active { get; set; }

    /// <summary>
    /// A grandfathered (GF) code: its employees keep it, but new JDs go under the union code. Confirming
    /// hides it from writing and adds its JDs to the union class's envelope; it is not a different job.
    /// </summary>
    public bool Grandfathered { get; set; }

    /// <summary>Corpus JDs filed under this code.</summary>
    public int Jds { get; set; }

    /// <summary>Of those, JDs that name a union whose members get their own code (RP, CX, TX, RX, HX, SV).</summary>
    public int UnionJds { get; set; }

    /// <summary>The unions those JDs name.</summary>
    public List<string> Units { get; set; } = [];

    /// <summary>When the latest of those JDs was added; null when all came with the first load.</summary>
    public DateTimeOffset? LatestUnionJdAt { get; set; }

    public List<SuccessorSuggestion> Suggestions { get; set; } = [];
}

public sealed class UnionSuccessorPair
{
    public string FromCode { get; set; } = "";
    public string FromTitle { get; set; } = "";
    public string ToCode { get; set; } = "";
    public string ToTitle { get; set; } = "";
    public DateTimeOffset DecidedAt { get; set; }
}

public sealed class DismissedClass
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTimeOffset DecidedAt { get; set; }
}

public sealed class UnionSuccessorReview
{
    public List<UnionSuccessorItem> Items { get; set; } = [];
    public List<UnionSuccessorPair> Confirmed { get; set; } = [];
    public List<DismissedClass> Dismissed { get; set; } = [];
}

/// <summary>
/// Classes that may have been moved into a union without the derived pairing seeing it, for an admin
/// to confirm or reject (decided 2026-12-11, like matching standards to codes).
///
/// The derivation pairs a non-represented code with its union successor only when the titles are
/// identical but for the suffix. Payroll titles are cut to fit a field, so the same job is sometimes
/// spelled two ways — "BEH HEALTH PSYCHIATRIC PROFL 4" (005726) and "BEH HEALTH PSYCHTRC PROFL 4 HX"
/// (004464) — and both stayed in the class list. Two signals put a class here:
///
/// - Spelling: a union code whose title is the same words, one abbreviated ("PSYCHTRC" keeps
///   "PSYCHIATRIC"'s letters in order), at the same level.
/// - JDs: a JD filed under the class names a union whose members get their own suffixed code (RP, CX,
///   TX, RX, HX, SV). The first such JD flags it, so new accretions surface as JDs come in. Other units
///   (SX, K7 …) are represented under unsuffixed codes, so they flag nothing.
///
/// Nothing is paired without a person. A confirmed pair supersedes the code like a derived one, and the
/// Retire step then moves its JDs and saved JDs to the successor.
/// </summary>
public sealed class UnionSuccessors
{
    /// <summary>Unions whose accretion issues a suffixed code — the same set the derivation pairs on.</summary>
    private static readonly HashSet<string> AccretionUnits = ["RP", "CX", "TX", "RX", "HX", "SV"];

    /// <summary>Below this a suggestion for a flagged class is noise.</summary>
    private const double MinScore = 0.5;

    private const int MaxSuggestions = 3;

    private readonly AppDbContext _db;
    private readonly ITitleCodeService _titleCodes;

    public UnionSuccessors(AppDbContext db, ITitleCodeService titleCodes)
    {
        _db = db;
        _titleCodes = titleCodes;
    }

    /// <summary>The union a JD's union field names: its leading token, "HX" from "HX - Health Care Professionals".</summary>
    public static string UnitOf(string unionCode) =>
        new string((unionCode ?? "").Trim().TakeWhile(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>
    /// The same job spelled two ways: once the union suffix and GF are dropped, the same number of
    /// words, each equal or one an abbreviation of the other (same first letter, letters in order), and
    /// "&amp;" read as "AND". Identical titles are the derivation's, not this.
    /// </summary>
    public static bool SameTitle(string a, string b)
    {
        var x = Words(a);
        var y = Words(b);
        if (x.Count != y.Count || x.SequenceEqual(y))
        {
            return false;
        }

        for (var i = 0; i < x.Count; i++)
        {
            var digits = x[i].All(char.IsDigit) || y[i].All(char.IsDigit);
            if (digits ? x[i] != y[i] : !StandardMatching.Corresponds(x[i], y[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static List<string> Words(string title) =>
        TitleCodeIndex.BaseTitle(title).ToLowerInvariant()
            .Replace("&", " and ", StringComparison.Ordinal)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToList();

    /// <summary>A code an accretion retires: no union suffix, or grandfathered.</summary>
    private static bool CanBeRetired(string title) =>
        TitleCodeIndex.IsNonRepresentedTitle(title) || TitleCodeIndex.IsGrandfatheredTitle(title);

    /// <summary>A decision's successor, padded; empty for a dismissal.</summary>
    private static string SuccessorKey(string? code) =>
        string.IsNullOrWhiteSpace(code) ? "" : TitleCodeIndex.Pad(code);

    private static string Level(string title) =>
        string.Join(' ', Words(title).Where(w => w.All(char.IsDigit)));

    public async Task<UnionSuccessorReview> ReviewAsync(CancellationToken ct = default)
    {
        var index = await _titleCodes.GetAsync(ct);
        var decisions = await _db.UnionSuccessorDecisions.AsNoTracking().ToListAsync(ct);
        var rejected = decisions.Where(d => !d.IsMatch && d.ToCode != "")
            .Select(d => (TitleCodeIndex.Pad(d.FromCode), TitleCodeIndex.Pad(d.ToCode)))
            .ToHashSet();
        var dismissed = decisions.Where(d => !d.IsMatch && d.ToCode == "")
            .Select(d => TitleCodeIndex.Pad(d.FromCode))
            .ToHashSet(StringComparer.Ordinal);

        // JDs an author wrote here carry the class's own union, so they are no evidence about it.
        var jds = await _db.JobDescriptions.AsNoTracking()
            .Where(j => j.Origin != CorpusOrigin.Authored)
            .Select(j => new { j.UcJobCode, j.UnionCode, j.AddedAt })
            .ToListAsync(ct);
        var byCode = jds.GroupBy(j => TitleCodeIndex.Pad(j.UcJobCode)).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        int JdsUnder(string code) => byCode.GetValueOrDefault(TitleCodeIndex.Pad(code))?.Count ?? 0;

        var successors = index.All
            .Where(t => TitleCodeIndex.IsUnionSuccessor(t) && !index.IsSuperseded(t.Code))
            .DistinctBy(t => TitleCodeIndex.Pad(t.Code))
            .ToList();

        // A class a successor could retire: no union suffix (or grandfathered), still current, and in
        // use — or with JDs here, which says it is.
        bool Retirable(TitleCode t) =>
            CanBeRetired(t.Title)
            && t.ActiveOverride != false
            && !index.IsSuperseded(t.Code)
            && !dismissed.Contains(TitleCodeIndex.Pad(t.Code));

        var items = new Dictionary<string, UnionSuccessorItem>(StringComparer.Ordinal);
        UnionSuccessorItem ItemFor(TitleCode t)
        {
            var key = TitleCodeIndex.Pad(t.Code);
            if (!items.TryGetValue(key, out var item))
            {
                item = new UnionSuccessorItem
                {
                    Code = t.Code,
                    Title = t.Title,
                    Active = t.IsInUse,
                    Grandfathered = TitleCodeIndex.IsGrandfatheredTitle(t.Title),
                    Jds = JdsUnder(t.Code),
                };
                items[key] = item;
            }

            return item;
        }

        void Suggest(UnionSuccessorItem item, TitleCode to, bool sameTitle, double score)
        {
            if (rejected.Contains((TitleCodeIndex.Pad(item.Code), TitleCodeIndex.Pad(to.Code)))
                || item.Suggestions.Any(s => TitleCodeIndex.Pad(s.Code) == TitleCodeIndex.Pad(to.Code)))
            {
                return;
            }

            item.Suggestions.Add(new SuccessorSuggestion
            {
                Code = to.Code,
                Title = to.Title,
                Active = to.IsInUse,
                SameTitle = sameTitle,
                Score = Math.Round(score, 2),
                Jds = JdsUnder(to.Code),
            });
        }

        // Spelling: the same words at the same level, one side abbreviated.
        var successorsByLevel = successors.GroupBy(t => Level(t.Title)).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var from in index.All.Where(t => (t.IsInUse || TitleCodeIndex.IsGrandfatheredTitle(t.Title) || JdsUnder(t.Code) > 0) && Retirable(t)))
        {
            foreach (var to in successorsByLevel.GetValueOrDefault(Level(from.Title)) ?? [])
            {
                if (SameTitle(from.Title, to.Title))
                {
                    Suggest(ItemFor(from), to, sameTitle: true, score: 1);
                }
            }
        }

        // JDs: a class whose JDs name a union that issues its own codes.
        foreach (var (code, list) in byCode)
        {
            var unionJds = list.Where(j => AccretionUnits.Contains(UnitOf(j.UnionCode))).ToList();
            var from = index.FindByCode(code);
            if (unionJds.Count == 0 || from is null || !TitleCodeIndex.IsNonRepresentedTitle(from.Title) || !Retirable(from))
            {
                continue;
            }

            var item = ItemFor(from);
            item.UnionJds = unionJds.Count;
            item.Units = unionJds.Select(j => UnitOf(j.UnionCode)).Distinct().Order(StringComparer.Ordinal).ToList();
            item.LatestUnionJdAt = unionJds.Max(j => j.AddedAt);

            var fromKey = TitleNormalizer.TitleCodeKey(from.Title);
            var ranked = (successorsByLevel.GetValueOrDefault(Level(from.Title)) ?? [])
                .Where(t => item.Units.Contains(BargainingUnits.FromTitle(t.Title) ?? ""))
                .Select(t => (Code: t, Score: StandardMatching.Similarity(fromKey, TitleNormalizer.TitleCodeKey(t.Title), from.Title)))
                .Where(x => x.Score >= MinScore)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Code.Code, StringComparer.Ordinal)
                .Take(MaxSuggestions);
            foreach (var (to, score) in ranked)
            {
                Suggest(item, to, SameTitle(from.Title, to.Title), score);
            }
        }

        foreach (var item in items.Values)
        {
            item.Suggestions = item.Suggestions
                .OrderByDescending(s => s.SameTitle)
                .ThenByDescending(s => s.Score)
                .ThenBy(s => s.Code, StringComparer.Ordinal)
                .ToList();
        }

        string TitleOf(string code) => index.FindByCode(code)?.Title ?? "";
        return new UnionSuccessorReview
        {
            // A flag from JDs with nothing to suggest still shows: the reference may not have the new code yet.
            // Newest JD evidence first, so a class that just turned up is at the top.
            Items = items.Values
                .Where(i => i.Suggestions.Count > 0 || i.UnionJds > 0)
                .OrderByDescending(i => i.LatestUnionJdAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(i => i.UnionJds)
                .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Confirmed = decisions.Where(d => d.IsMatch)
                .OrderBy(d => TitleOf(d.FromCode), StringComparer.OrdinalIgnoreCase)
                .Select(d => new UnionSuccessorPair
                {
                    FromCode = d.FromCode,
                    FromTitle = TitleOf(d.FromCode),
                    ToCode = d.ToCode,
                    ToTitle = TitleOf(d.ToCode),
                    DecidedAt = d.DecidedAt,
                })
                .ToList(),
            Dismissed = decisions.Where(d => !d.IsMatch && d.ToCode == "")
                .OrderBy(d => TitleOf(d.FromCode), StringComparer.OrdinalIgnoreCase)
                .Select(d => new DismissedClass { Code = d.FromCode, Title = TitleOf(d.FromCode), DecidedAt = d.DecidedAt })
                .ToList(),
        };
    }

    /// <summary>
    /// Record a decision. Confirming makes <paramref name="toCode"/> the class's successor (replacing any
    /// earlier one) and takes effect at once; rejecting hides that pairing. An empty
    /// <paramref name="toCode"/> with <paramref name="isMatch"/> false dismisses the class: it is not
    /// being replaced, so its union JDs stop flagging it.
    /// </summary>
    public async Task DecideAsync(string fromCode, string toCode, bool isMatch, int? userId, CancellationToken ct = default)
    {
        var index = await _titleCodes.GetAsync(ct);
        var from = index.FindByCode(fromCode) ?? throw new ArgumentException($"No UC job code {fromCode}.");
        if (!CanBeRetired(from.Title))
        {
            throw new ArgumentException($"{from.Code} {from.Title} is already a union code.");
        }

        var toKey = "";
        if (string.IsNullOrWhiteSpace(toCode))
        {
            if (isMatch)
            {
                throw new ArgumentException("Say which union code replaces it.");
            }
        }
        else
        {
            var to = index.FindByCode(toCode) ?? throw new ArgumentException($"No UC job code {toCode.Trim()}.");
            if (!TitleCodeIndex.IsUnionSuccessor(to))
            {
                throw new ArgumentException($"{to.Code} {to.Title} isn't a current union code (RP, CX, TX, RX, HX or SV, not grandfathered).");
            }

            if (TitleCodeIndex.Pad(to.Code) == TitleCodeIndex.Pad(from.Code))
            {
                throw new ArgumentException("A code can't replace itself.");
            }

            toKey = to.Code;
        }

        // One decision per pair; a confirmed successor replaces an earlier one and lifts a dismissal.
        var fromPad = TitleCodeIndex.Pad(from.Code);
        var existing = (await _db.UnionSuccessorDecisions.ToListAsync(ct))
            .Where(d => TitleCodeIndex.Pad(d.FromCode) == fromPad)
            .ToList();
        _db.UnionSuccessorDecisions.RemoveRange(existing.Where(d =>
            SuccessorKey(d.ToCode) == SuccessorKey(toKey) || (isMatch && (d.IsMatch || d.ToCode == ""))));

        _db.UnionSuccessorDecisions.Add(new UnionSuccessorDecision
        {
            FromCode = from.Code,
            ToCode = toKey,
            IsMatch = isMatch,
            DecidedByUserId = userId,
            DecidedAt = DateTimeOffset.UtcNow,
        });
        await _db.SaveChangesAsync(ct);
        _titleCodes.Invalidate();
    }

    /// <summary>
    /// Undo a decision: the class goes back to the review. A class already retired under a confirmed
    /// pair stays retired — its JDs were refiled — but new JDs under its code are no longer moved.
    /// </summary>
    public async Task UndoAsync(string fromCode, string toCode, CancellationToken ct = default)
    {
        var fromPad = TitleCodeIndex.Pad(fromCode);
        var matches = (await _db.UnionSuccessorDecisions.ToListAsync(ct))
            .Where(d => TitleCodeIndex.Pad(d.FromCode) == fromPad && SuccessorKey(d.ToCode) == SuccessorKey(toCode))
            .ToList();
        _db.UnionSuccessorDecisions.RemoveRange(matches);
        await _db.SaveChangesAsync(ct);
        _titleCodes.Invalidate();
    }
}
