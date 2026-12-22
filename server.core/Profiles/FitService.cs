namespace Server.Core.Profiles;

/// <summary>
/// A real JD that fits its assigned class poorly — low coverage of that class's envelope — and is
/// therefore a candidate for reclassification or for the review-and-nudge workflow.
/// </summary>
/// <summary>
/// A function in a real JD that its class envelope does not cover, and the share of that
/// position's time it holds.
///
/// A named type rather than a tuple, and that is not style. A ValueTuple exposes its members as
/// FIELDS, which System.Text.Json ignores — every entry serialized as an empty object, so the
/// review screen's actual content arrived as blank rows with no error anywhere.
/// </summary>
public sealed class IdiosyncraticFunction
{
    public string Name { get; set; } = "";
    public double Pct { get; set; }
}

public sealed class Misfit
{
    public string Slug { get; set; } = "";
    public string ClassTitle { get; set; } = "";
    public string UcJobCode { get; set; } = "";
    public string SourceFile { get; set; } = "";

    /// <summary>
    /// How much of the JD its class envelope covers, or null when its class has no coverage report:
    /// a JD can be on the queue for supervising alone.
    /// </summary>
    public double? CoveredPct { get; set; }

    /// <summary>
    /// Set when the JD says the position supervises but its class can't (<see cref="Titles.Supervision.WhyNot"/>):
    /// the class isn't a supervisor or manager class, or it is union-represented. Out of envelope
    /// whatever its coverage, so it is on the queue even at 100%.
    /// </summary>
    public string? SupervisionProblem { get; set; }

    /// <summary>The work this JD does that its class envelope does not account for.</summary>
    public List<IdiosyncraticFunction> Idiosyncratic { get; set; } = [];

    /// <summary>Set when an admin has reviewed it and found it belongs in this class.</summary>
    public FitReviewInfo? Reviewed { get; set; }
}

public sealed class FitReviewInfo
{
    public Domain.FitReviewKind Kind { get; set; }

    /// <summary>For a rewrite: the class it was rewritten to fit.</summary>
    public string? RewrittenTo { get; set; }

    public string? By { get; set; }
    public DateTimeOffset At { get; set; }
    public string? Note { get; set; }

    public static FitReviewInfo Of(Domain.JdFitReview r) => new()
    {
        Kind = r.Kind,
        RewrittenTo = r.RewrittenTo,
        By = r.ReviewedByName,
        At = r.ReviewedAt,
        Note = r.Note,
    };
}

public sealed class FitSummary
{
    public int TotalJds { get; set; }
    public List<Misfit> Misfits { get; set; } = [];
    public int Threshold { get; set; }
}

public interface IFitService
{
    Task<FitSummary> GetMisfitsAsync(int threshold = 90, CancellationToken ct = default);
}

/// <summary>
/// Collects, across every class, the JDs whose fit against their own envelope falls below a
/// threshold. Ported from the POC's src/lib/profile/fit.ts.
///
/// Reads the coverage already stored on each profile and recomputes nothing. That is deliberate:
/// this is a browsing surface over work done at ingest, and recomputing would make opening a list
/// page cost a corpus scan.
///
/// It also lists every JD that supervises in a class that can't (decided 2026-12-22, not in the
/// POC): a position supervising in a non-supervisory or union-represented class is out of its
/// class's envelope however well its duties fit, and is a reclassification candidate. The rule is
/// the build's own (<see cref="Titles.Supervision"/>), so an authored JD can never break it and a
/// real one is caught here. Finding them reads two columns of the JDs that say they supervise —
/// a narrow query, not a load of the corpus.
/// </summary>
public sealed class FitService : IFitService
{
    private readonly IClassProfileRepository _profiles;
    private readonly Data.AppDbContext? _db;

    /// <param name="db">Where reviews are kept; without it no misfit shows as reviewed.</param>
    public FitService(IClassProfileRepository profiles, Data.AppDbContext? db = null)
    {
        _profiles = profiles;
        _db = db;
    }

    public async Task<FitSummary> GetMisfitsAsync(int threshold = 90, CancellationToken ct = default)
    {
        var misfits = new List<Misfit>();
        var totalJds = 0;
        var reviews = _db is null
            ? []
            : await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(_db.JdFitReviews, ct);
        var reviewed = reviews.ToDictionary(r => r.SourceFile, StringComparer.Ordinal);

        var profiles = await _profiles.GetAllAsync(ct);
        var byKey = new Dictionary<(string Slug, string SourceFile), Misfit>();

        foreach (var p in profiles)
        {
            // A profile with no coverage report has not been through ingest's comparison step, so
            // there is nothing to judge it against — skip rather than count it as a perfect fit.
            if (p.Coverage is null)
            {
                continue;
            }

            totalJds += p.Coverage.N;

            foreach (var jd in p.Coverage.PerJd)
            {
                if (jd.CoveredPct >= threshold)
                {
                    continue;
                }

                var misfit = new Misfit
                {
                    Slug = p.Slug,
                    ClassTitle = p.Title,
                    UcJobCode = p.UcJobCode,
                    SourceFile = jd.SourceFile,
                    CoveredPct = jd.CoveredPct,
                    Idiosyncratic = jd.Uncovered
                        .OrderBy(u => u.Ordinal)
                        .Select(u => new IdiosyncraticFunction { Name = u.Name, Pct = u.Pct })
                        .ToList(),
                    // A review holds for the class it was made in only.
                    Reviewed = reviewed.TryGetValue(jd.SourceFile, out var r)
                               && Titles.TitleCodeIndex.Pad(r.UcJobCode) == Titles.TitleCodeIndex.Pad(p.UcJobCode)
                        ? FitReviewInfo.Of(r)
                        : null,
                };
                misfits.Add(misfit);
                byKey[(p.Slug, jd.SourceFile)] = misfit;
            }
        }

        await AddSupervisionProblemsAsync(profiles, misfits, byKey, reviewed, ct);

        return new FitSummary
        {
            TotalJds = totalJds,
            // A JD that supervises where its class can't is out of envelope by rule, so those come
            // first; then worst fit first. This is a work queue: what needs attention belongs on top.
            Misfits = misfits
                .OrderBy(m => m.SupervisionProblem is null ? 1 : 0)
                .ThenBy(m => m.CoveredPct ?? double.MaxValue)
                .ToList(),
            Threshold = threshold,
        };
    }

    /// <summary>
    /// Mark the JDs that supervise where their class can't, adding those that fit well enough not
    /// to be on the queue already. The class's Career Tracks level decides, as on the build.
    /// </summary>
    private async Task AddSupervisionProblemsAsync(
        List<Domain.ClassProfile> profiles,
        List<Misfit> misfits,
        Dictionary<(string Slug, string SourceFile), Misfit> byKey,
        Dictionary<string, Domain.JdFitReview> reviewed,
        CancellationToken ct)
    {
        if (_db is null)
        {
            return;
        }

        var supervising = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            _db.JobDescriptions
                .Where(j => j.Supervises == true)
                .Select(j => new { j.SourceFile, j.UcJobCode }),
            ct);
        if (supervising.Count == 0)
        {
            return;
        }

        var listing = (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(_db.CtTitles, ct))
            .GroupBy(c => Titles.TitleCodeIndex.Pad(c.UcJobCode), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var classes = profiles
            .GroupBy(p => Titles.TitleCodeIndex.Pad(p.UcJobCode), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        foreach (var jd in supervising)
        {
            var code = Titles.TitleCodeIndex.Pad(jd.UcJobCode);
            if (!classes.TryGetValue(code, out var p))
            {
                continue;
            }

            var ctRow = listing.GetValueOrDefault(code);
            if (Titles.Supervision.WhyNot(p, ctRow) is null)
            {
                continue;
            }

            if (!byKey.TryGetValue((p.Slug, jd.SourceFile), out var misfit))
            {
                var coverage = p.Coverage?.PerJd.FirstOrDefault(c => c.SourceFile == jd.SourceFile);
                misfit = new Misfit
                {
                    Slug = p.Slug,
                    ClassTitle = p.Title,
                    UcJobCode = p.UcJobCode,
                    SourceFile = jd.SourceFile,
                    CoveredPct = coverage?.CoveredPct,
                    Idiosyncratic = coverage is null
                        ? []
                        : coverage.Uncovered
                            .OrderBy(u => u.Ordinal)
                            .Select(u => new IdiosyncraticFunction { Name = u.Name, Pct = u.Pct })
                            .ToList(),
                    Reviewed = reviewed.TryGetValue(jd.SourceFile, out var r)
                               && Titles.TitleCodeIndex.Pad(r.UcJobCode) == code
                        ? FitReviewInfo.Of(r)
                        : null,
                };
                misfits.Add(misfit);
                byKey[(p.Slug, jd.SourceFile)] = misfit;
            }

            misfit.SupervisionProblem = Titles.Supervision.IsSupervisory(p.Title, ctRow)
                ? $"Supervises, but {p.Title} is union-represented ({Titles.BargainingUnits.For(p)}), so its positions can't supervise."
                : $"Supervises, but {p.Title} isn't a supervisor or manager class, so its positions can lead but not supervise.";
        }
    }
}
