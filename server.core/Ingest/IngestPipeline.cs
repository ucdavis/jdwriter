using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Server.Core.Ai;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Profiles;
using Server.Core.Titles;

namespace Server.Core.Ingest;

/// <summary>A class present in the corpus that has no profile yet.</summary>
public sealed class PendingClass
{
    public string Code { get; set; } = "";
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public int FileCount { get; set; }

    /// <summary>
    /// The class exists only as a starter envelope bootstrapped from its standard; ingesting replaces
    /// that with one learned from these JDs, on the same class.
    /// </summary>
    public bool ReplacesStarter { get; set; }
}

/// <summary>
/// The ingest pipeline: scan the corpus, find classes without a profile, and ingest one class
/// end to end — parse, aggregate, consolidate, synthesize an envelope, compute coverage, persist.
/// Ported from the POC's src/lib/ingest/pipeline.ts, with SQL in place of JSON files.
/// </summary>
public sealed partial class IngestPipeline
{
    private readonly AppDbContext _db;
    private readonly ITitleCodeService _titleCodes;
    private readonly IStructuredLlm _llm;
    private readonly Consolidator _consolidator;
    private readonly EnvelopeSynthesizer _envelopes;
    private readonly ILogger<IngestPipeline> _logger;

    public IngestPipeline(
        AppDbContext db,
        ITitleCodeService titleCodes,
        IStructuredLlm llm,
        Consolidator consolidator,
        EnvelopeSynthesizer envelopes,
        ILogger<IngestPipeline> logger)
    {
        _db = db;
        _titleCodes = titleCodes;
        _llm = llm;
        _consolidator = consolidator;
        _envelopes = envelopes;
        _logger = logger;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugChar();

    [GeneratedRegex("^-|-$")]
    private static partial Regex EdgeDashes();

    public static string SlugForClass(string code, string title) =>
        $"{code}-{EdgeDashes().Replace(NonSlugChar().Replace(title.ToLowerInvariant(), "-"), "")}";

    /// <summary>
    /// Parse every JD under the corpus root, recursively, and group by UC job code.
    ///
    /// A JD exported under a superseded code belongs to the SUCCESSOR class, and the remap happens
    /// here at scan time rather than later. Doing it here means every downstream step — grouping,
    /// slug, aggregate, profile identity — follows automatically, and a re-ingest cannot resurrect
    /// the deprecated class.
    /// </summary>
    public async Task<Dictionary<string, List<HrtmsRecord>>> ScanCorpusAsync(
        string corpusDir, CancellationToken ct = default)
    {
        var byCode = new Dictionary<string, List<HrtmsRecord>>(StringComparer.Ordinal);
        if (!Directory.Exists(corpusDir))
        {
            return byCode;
        }

        var index = await _titleCodes.GetAsync(ct);

        var files = Directory.EnumerateFiles(corpusDir, "*", SearchOption.AllDirectories)
            .Where(p => p.ToLowerInvariant().EndsWith(".html", StringComparison.Ordinal))
            .Select(p => Path.GetRelativePath(corpusDir, p).Replace(Path.DirectorySeparatorChar, '/'))
            .OrderBy(p => p, StringComparer.Ordinal);

        foreach (var rel in files)
        {
            ct.ThrowIfCancellationRequested();

            // Cleaned before parsing: these records feed the class build and its model calls.
            var html = await File.ReadAllTextAsync(Path.Combine(corpusDir, rel), ct);
            var rec = HrtmsParser.Parse(PersonalInfo.Remove(html).Text, rel);

            var sup = index.SupersededBy(rec.UcJobCode);
            if (sup is not null)
            {
                // Keep what the export actually said, so the rewrite is auditable rather than
                // invisible.
                rec.OriginalUcJobCode = rec.UcJobCode;
                rec.UcJobCode = sup.ToCode;
                rec.UcJobTitle = sup.ToTitle;
            }

            if (!byCode.TryGetValue(rec.UcJobCode, out var list))
            {
                list = [];
                byCode[rec.UcJobCode] = list;
            }

            list.Add(rec);
        }

        return byCode;
    }

    /// <summary>
    /// Classes present in the corpus that have not learned from it yet: those with no class at all,
    /// and those that exist only as a starter envelope bootstrapped from their standard. A starter
    /// is matched by job code, so its new exports are not hidden behind the class it will become.
    /// </summary>
    public async Task<List<PendingClass>> PendingClassesAsync(string corpusDir, CancellationToken ct = default)
    {
        var profiles = await _db.ClassProfiles.AsNoTracking()
            .Select(p => new { p.UcJobCode, p.Slug, p.Title, p.EnvelopeSource, p.CorpusSize })
            .ToListAsync(ct);

        var pending = new List<PendingClass>();
        foreach (var (code, recs) in await ScanCorpusAsync(corpusDir, ct))
        {
            var existing = profiles.FirstOrDefault(p => TitleCodeIndex.Pad(p.UcJobCode) == TitleCodeIndex.Pad(code));
            var starter = existing != null && existing.EnvelopeSource == EnvelopeSource.Standard && existing.CorpusSize == 0;
            if (existing != null && !starter)
            {
                continue;
            }

            pending.Add(new PendingClass
            {
                Code = code,
                Slug = existing?.Slug ?? SlugForClass(code, recs[0].UcJobTitle),
                Title = existing?.Title ?? ProfileAggregator.Titleize(recs[0].UcJobTitle),
                FileCount = recs.Count,
                ReplacesStarter = starter,
            });
        }

        return pending.OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Ingest one class from its parsed records.
    ///
    /// The envelope is always rebuilt from the corpus — including one an admin edited by hand. That
    /// is a deliberate product decision (2026-10-02): edits are not lost so much as superseded, because
    /// the JDs written against an edited envelope flow back into the corpus, and the envelope and the
    /// corpus converge over time. The admin screens warn before a hand-edited envelope is rebuilt.
    /// </summary>
    /// <param name="slug">
    /// The class to write to. Defaults to one derived from the first record; pass an existing
    /// class's slug to refresh it even when export titles vary.
    /// </param>
    public async Task<ClassProfile> IngestRecordsAsync(
        IReadOnlyList<HrtmsRecord> records, string? slug = null, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfZero(records.Count);

        if (slug is null)
        {
            // Find the class by its job code, not by a slug derived from this batch's title. A class
            // bootstrapped from its standard took its slug from the standard's title; one derived
            // from the exports' payroll title would miss it and create a second class for the code.
            var code = TitleCodeIndex.Pad(records[0].UcJobCode);
            var known = await _db.ClassProfiles.AsNoTracking()
                .Select(p => new { p.UcJobCode, p.Slug })
                .ToListAsync(ct);
            slug = known.FirstOrDefault(p => TitleCodeIndex.Pad(p.UcJobCode) == code)?.Slug
                   ?? SlugForClass(records[0].UcJobCode, records[0].UcJobTitle);
        }
        var profile = ProfileAggregator.Aggregate(records, slug);

        var existing = await _db.ClassProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Slug == slug, ct);

        if (_llm.HasApiKey)
        {
            try
            {
                var consolidated = await _consolidator.ConsolidateAsync(records, ct);
                profile.ConsolidatedFunctions = consolidated.FunctionGroups;
                profile.ConsolidatedQuals = [.. consolidated.Certifications, .. consolidated.MinQualifications];
                profile.DroppedItems =
                [
                    .. consolidated.DroppedFunctions.Select((t, i) =>
                        new ProfileDroppedItem { Kind = DroppedItemKind.Function, Ordinal = i, Text = t }),
                    .. consolidated.DroppedQualifications.Select((t, i) =>
                        new ProfileDroppedItem { Kind = DroppedItemKind.Qualification, Ordinal = i, Text = t }),
                ];

                profile.Envelope = await _envelopes.SynthesizeAsync(profile, ct);
                profile.EnvelopeSource = Domain.EnvelopeSource.Claude;
            }
            catch (Exception ex)
            {
                // An ingest that fails on a model call should still produce a usable class rather
                // than leaving the corpus unrepresented. The fallback is marked as such so it is
                // obvious the envelope was not synthesized.
                _logger.LogWarning(ex, "Envelope synthesis failed for {Slug}; falling back to deterministic", slug);
                profile.Envelope = EnvelopeSynthesizer.Deterministic(profile);
                profile.EnvelopeSource = Domain.EnvelopeSource.Deterministic;
            }
        }
        else
        {
            profile.Envelope = EnvelopeSynthesizer.Deterministic(profile);
            profile.EnvelopeSource = Domain.EnvelopeSource.Deterministic;
        }

        // House rules for education, applied in code whatever wrote the envelope.
        if (profile.Envelope is not null)
        {
            QualificationRules.Apply(profile.Envelope);
        }

        // Backwards coverage needs the consolidated groups set above, so it runs last.
        profile.Coverage = CoverageCalculator.ComputeCoverage(profile, records);
        profile.LastIngestedAt = DateTimeOffset.UtcNow;

        if (existing is null)
        {
            _db.ClassProfiles.Add(profile);
            await _db.SaveChangesAsync(ct);
            return profile;
        }

        return await ReplaceContentsAsync(existing.Id, profile, ct);
    }

    /// <summary>Scan and ingest a single class by code.</summary>
    public async Task<ClassProfile> IngestClassAsync(
        string corpusDir, string code, CancellationToken ct = default)
    {
        var corpus = await ScanCorpusAsync(corpusDir, ct);
        corpus.TryGetValue(code, out var recs);
        recs ??= [];

        // The export folder holds only HRTMS exports. JDs the app added — authored and classified —
        // live in the database, and count toward the class the same way.
        var added = await _db.JobDescriptions.AsNoTracking()
            .Where(j => j.UcJobCode == code && j.Origin != CorpusOrigin.Export)
            .Include(j => j.Responsibilities).ThenInclude(r => r.Duties)
            .Include(j => j.Qualifications)
            .AsSplitQuery()
            .ToListAsync(ct);
        recs.AddRange(added.Select(j => j.ToHrtmsRecord()));

        if (recs.Count == 0)
        {
            throw new InvalidOperationException($"No JDs found for code {code}");
        }

        return await IngestRecordsAsync(recs, ct: ct);
    }

    /// <summary>One parsed JD by class code and source file, for the review viewer.</summary>
    public async Task<HrtmsRecord?> FindJdAsync(
        string corpusDir, string code, string sourceFile, CancellationToken ct = default)
    {
        var corpus = await ScanCorpusAsync(corpusDir, ct);
        return corpus.TryGetValue(code, out var recs)
            ? recs.FirstOrDefault(r => r.SourceFile == sourceFile)
            : null;
    }

    /// <summary>All parsed JDs for a class.</summary>
    public async Task<List<HrtmsRecord>> RecordsForClassAsync(
        string corpusDir, string code, CancellationToken ct = default)
    {
        var corpus = await ScanCorpusAsync(corpusDir, ct);
        return corpus.TryGetValue(code, out var recs) ? recs : [];
    }

    /// <summary>
    /// Copy an envelope free of its database identity, so a preserved manual envelope can be
    /// re-attached to a freshly built profile instead of being re-parented in place.
    /// </summary>
    /// <summary>
    /// Re-ingest replaces everything derived from the records, but keeps the profile row itself.
    ///
    /// The row must survive: saved JDs reference it, and that reference deliberately restricts
    /// deletion — a JD someone wrote against a class must not vanish, or be orphaned, because the
    /// class was refreshed with new exports. Deleting and re-adding the profile (as the port first
    /// did) therefore fails as soon as one JD has been saved against the class.
    ///
    /// Children are replaced rather than merged: every one is derived from the records, so a
    /// partial update would leave stale rows from the previous corpus behind. Removal and
    /// insertion are separate saves inside one transaction, so the one-to-one envelope and
    /// coverage rows never collide on their unique profile key.
    /// </summary>
    private async Task<ClassProfile> ReplaceContentsAsync(int profileId, ClassProfile fresh, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var p = await _db.ClassProfiles
            .Include(x => x.Envelope!).ThenInclude(e => e.KeyResponsibilities).ThenInclude(r => r.Duties)
            .Include(x => x.Envelope!).ThenInclude(e => e.Items)
            .Include(x => x.Coverage!).ThenInclude(c => c.PerJd).ThenInclude(j => j.Uncovered)
            .Include(x => x.Distributions).ThenInclude(d => d.Values)
            .Include(x => x.Functions).ThenInclude(f => f.SampleDuties)
            .Include(x => x.Qualifications)
            .Include(x => x.ConsolidatedFunctions).ThenInclude(f => f.Members)
            .Include(x => x.ConsolidatedFunctions).ThenInclude(f => f.SampleDuties)
            .Include(x => x.ConsolidatedQuals).ThenInclude(q => q.Members)
            .Include(x => x.DroppedItems)
            .Include(x => x.SourceFiles)
            .AsSplitQuery()
            .SingleAsync(x => x.Id == profileId, ct);

        if (p.Envelope != null)
        {
            _db.Remove(p.Envelope);
        }

        if (p.Coverage != null)
        {
            _db.Remove(p.Coverage);
        }

        _db.RemoveRange(p.Distributions);
        _db.RemoveRange(p.Functions);
        _db.RemoveRange(p.Qualifications);
        _db.RemoveRange(p.ConsolidatedFunctions);
        _db.RemoveRange(p.ConsolidatedQuals);
        _db.RemoveRange(p.DroppedItems);
        _db.RemoveRange(p.SourceFiles);
        await _db.SaveChangesAsync(ct);

        // The title is NOT replaced: a class keeps the name it was created with. A class bootstrapped
        // from its standard keeps the standard's readable title ("Financial Analyst 3 CX") rather than
        // turning into the payroll spelling ("Financial Anl 3 Cx") the moment real JDs arrive.
        p.UcJobCode = fresh.UcJobCode;
        p.CtJobFamily = fresh.CtJobFamily;
        p.CtJobFunction = fresh.CtJobFunction;
        p.PersonnelProgram = fresh.PersonnelProgram;
        p.CorpusSize = fresh.CorpusSize;
        p.RepresentativeSummary = fresh.RepresentativeSummary;
        p.EnvelopeSource = fresh.EnvelopeSource;
        p.GeneratedNote = fresh.GeneratedNote;
        p.LastIngestedAt = fresh.LastIngestedAt;
        p.Envelope = fresh.Envelope;
        p.Coverage = fresh.Coverage;
        p.Distributions = fresh.Distributions;
        p.Functions = fresh.Functions;
        p.Qualifications = fresh.Qualifications;
        p.ConsolidatedFunctions = fresh.ConsolidatedFunctions;
        p.ConsolidatedQuals = fresh.ConsolidatedQuals;
        p.DroppedItems = fresh.DroppedItems;
        p.SourceFiles = fresh.SourceFiles;
        await _db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);
        return p;
    }
}
