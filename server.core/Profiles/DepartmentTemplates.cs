using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Server.Core.Ai;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Ingest;
using Server.Core.Jd;

namespace Server.Core.Profiles;

/// <summary>UCPath business units, as authors know them: "DVMED" is Med, "DVCMP" is Cmp.</summary>
public static class BusinessUnits
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DVMED"] = "UC Davis Health",
        ["DVCMP"] = "Campus",
    };

    /// <summary>"DVMED" → "Med". No unit stated → "".</summary>
    public static string Short(string code)
    {
        var c = code.Trim().ToUpperInvariant();
        if (c.Length > 2 && c.StartsWith("DV", StringComparison.Ordinal))
        {
            c = c[2..];
        }

        return c.Length == 0 ? "" : c[0] + c[1..].ToLowerInvariant();
    }

    /// <summary>"DVMED" → "UC Davis Health"; a unit not known here by its code.</summary>
    public static string Name(string code) =>
        code.Trim().Length == 0 ? "Unit not stated" : Names.GetValueOrDefault(code.Trim(), code.Trim().ToUpperInvariant());

    /// <summary>Med first — it needs department templates most (licenses differ by department) — then Cmp, then the rest.</summary>
    public static int Order(string code) => code.Trim().ToUpperInvariant() switch
    {
        "DVMED" => 0,
        "DVCMP" => 1,
        "" => 3,
        _ => 2,
    };

    /// <summary>"Med: Int Med Cardiology"; just the department when no unit is stated.</summary>
    public static string Label(string code, string department)
    {
        var unit = Short(code);
        return unit.Length == 0 ? department : $"{unit}: {department}";
    }
}

/// <summary>One department of one unit, within one class, and whether it has a template yet.</summary>
public sealed class DepartmentGroup
{
    public int ClassProfileId { get; set; }
    public string Slug { get; set; } = "";
    public string ClassTitle { get; set; } = "";
    public string UcJobCode { get; set; } = "";
    public string BusinessUnit { get; set; } = "";
    public string Unit { get; set; } = "";
    public string UnitName { get; set; } = "";
    public string Department { get; set; } = "";
    public string Label { get; set; } = "";

    /// <summary>The department's JDs in the class now.</summary>
    public int JdCount { get; set; }

    /// <summary>Enough JDs to build a template from (<see cref="DepartmentTemplates.MinJds"/>).</summary>
    public bool Qualifies { get; set; }

    /// <summary>
    /// Licenses and certifications most of the department's JDs require that the class's envelope
    /// doesn't list: what a template would stop the envelope check from questioning.
    /// </summary>
    public List<string> CommonLicenses { get; set; } = [];

    public int? TemplateId { get; set; }

    /// <summary>How many JDs the template was built from; fewer than <see cref="JdCount"/> means it can be rebuilt.</summary>
    public int? TemplateJdCount { get; set; }

    public DateTimeOffset? TemplateUpdatedAt { get; set; }
}

/// <summary>
/// Department templates (<see cref="DepartmentTemplate"/>, decided 2026-12-10): which groups of a
/// class's JDs qualify, building a template from one, and putting a template's envelope in place of
/// the class's for a build.
///
/// A group is one department of one unit within one class. The unit is the one a department names
/// at its head ("MED: Int Med Cardiology" is Med — Health's departments say so there, not in their
/// business unit), else the business unit stated. Departments are matched the way
/// the department list matches them (<see cref="Departments.Same(string, string)"/>), so "INT MED
/// CARDIOLOGY" and "Int Med Cardiology" are one group, and so are JDs sharing a department code. A JD that states no unit (one written here,
/// or imported) joins the group of the same department in the class, so it counts once it is filed.
/// A group needs more than three JDs — <see cref="MinJds"/> — to be built from.
///
/// Building runs the same steps as a class (aggregate, consolidate, synthesize, qualification rules)
/// on the group's JDs only, with the same prompts: the model never sees which department it is.
/// </summary>
public sealed partial class DepartmentTemplates
{
    /// <summary>"More than three" JDs (asked 2026-12-10): fewer is too few to tell a department's normal from one position.</summary>
    public const int MinJds = 4;

    private static readonly JsonSerializerOptions Json = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly AppDbContext _db;
    private readonly IStructuredLlm _llm;
    private readonly Consolidator _consolidator;
    private readonly EnvelopeSynthesizer _envelopes;
    private readonly ILogger<DepartmentTemplates> _logger;

    public DepartmentTemplates(
        AppDbContext db,
        IStructuredLlm llm,
        Consolidator consolidator,
        EnvelopeSynthesizer envelopes,
        ILogger<DepartmentTemplates> logger)
    {
        _db = db;
        _llm = llm;
        _consolidator = consolidator;
        _envelopes = envelopes;
        _logger = logger;
    }

    /// <summary>"MED: Int Med Cardiology": a unit named at the head of the department, as UCPath writes Health's.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*([A-Za-z]{2,6})\s*:\s*(\S.*)$")]
    private static partial System.Text.RegularExpressions.Regex UnitPrefix();

    /// <summary>
    /// A JD's unit and department. Health's departments carry their unit in the name ("MED: Int Med
    /// Cardiology") while the export's business unit doesn't say so, so a prefix wins: "MED" is
    /// DVMED. Otherwise the business unit stated, and the department as written.
    /// </summary>
    public static (string BusinessUnit, string Department) Split(string businessUnit, string department)
    {
        var m = UnitPrefix().Match(department);
        if (m.Success)
        {
            return ("DV" + m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.Trim());
        }

        return (businessUnit.Trim().ToUpperInvariant(), department.Trim());
    }

    /// <summary>A JD's place in the grouping: enough to count it, never its text.</summary>
    private sealed record Member(int Id, string BusinessUnit, string Department, string Code = "");

    private sealed class Cluster
    {
        public string BusinessUnit { get; init; } = "";
        public List<string> Words { get; init; } = [];
        public HashSet<string> Codes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<int> Ids { get; } = [];
        public Dictionary<string, int> Spellings { get; } = new(StringComparer.Ordinal);

        /// <summary>The spelling most of its JDs use.</summary>
        public string Name => Spellings.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key;
    }

    /// <summary>
    /// One class's JDs grouped by unit and department. JDs that state a unit are grouped first; one
    /// that doesn't joins its department's largest group, or forms a group of its own.
    /// </summary>
    private static List<Cluster> Group(IEnumerable<Member> members)
    {
        var clusters = new List<Cluster>();
        var unstated = new List<(Member M, string Readable, List<string> Words, string Code)>();
        foreach (var m in members)
        {
            if (PersonalInfo.Remove(m.Department).Removed > 0)
            {
                continue;
            }

            var (unit, department) = Split(m.BusinessUnit, m.Department);
            var readable = Departments.Readable(department);
            var words = Departments.Words(readable);
            if (words.Count == 0)
            {
                continue;
            }

            var code = m.Code.Trim();
            if (unit.Length == 0)
            {
                unstated.Add((m, readable, words, code));
                continue;
            }

            Add(clusters.FirstOrDefault(c => c.BusinessUnit == unit && SameDepartment(c, code, words))
                ?? New(clusters, unit, words), m.Id, readable, code);
        }

        foreach (var (m, readable, words, code) in unstated)
        {
            var home = clusters.Where(c => SameDepartment(c, code, words)).OrderByDescending(c => c.Ids.Count).FirstOrDefault()
                       ?? New(clusters, "", words);
            Add(home, m.Id, readable, code);
        }

        return clusters;
    }

    private static Cluster New(List<Cluster> clusters, string unit, List<string> words)
    {
        var c = new Cluster { BusinessUnit = unit, Words = words };
        clusters.Add(c);
        return c;
    }

    /// <summary>One department code is one department, however it is spelled; without one, the names decide.</summary>
    private static bool SameDepartment(Cluster c, string code, List<string> words) =>
        (code.Length > 0 && c.Codes.Contains(code)) || Departments.Same(c.Words, words);

    private static void Add(Cluster c, int id, string readable, string code)
    {
        if (code.Length > 0)
        {
            c.Codes.Add(code);
        }

        c.Ids.Add(id);
        c.Spellings[readable] = c.Spellings.GetValueOrDefault(readable) + 1;
    }

    private static bool Matches(Cluster c, string businessUnit, string department)
    {
        var (unit, name) = Split(businessUnit, department);
        return c.BusinessUnit == unit && Departments.Same(c.Words, Departments.Words(Departments.Readable(name)));
    }

    /// <summary>
    /// Every group that qualifies, and every template built (whether or not its group still
    /// qualifies), by unit — Med first — then department, then class.
    /// </summary>
    public async Task<List<DepartmentGroup>> GroupsAsync(CancellationToken ct = default)
    {
        var profiles = await _db.ClassProfiles.AsNoTracking()
            .Select(p => new { p.Id, p.Slug, p.Title, p.UcJobCode })
            .ToListAsync(ct);
        var byCode = profiles.GroupBy(p => p.UcJobCode).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var members = await _db.JobDescriptions.AsNoTracking()
            .Where(j => j.DepartmentName != "")
            .Select(j => new { j.Id, j.UcJobCode, j.BusinessUnit, j.DepartmentName, j.DepartmentCode })
            .ToListAsync(ct);

        var templates = await _db.DepartmentTemplates.AsNoTracking().ToListAsync(ct);

        var licenses = (await _db.Set<JdQualificationItem>().AsNoTracking()
                .Where(q => q.Kind == JdQualificationKind.License)
                .Select(q => new { q.JobDescriptionId, q.Text })
                .ToListAsync(ct))
            .GroupBy(q => q.JobDescriptionId)
            .ToDictionary(g => g.Key, g => g.Select(q => q.Text).ToList());

        var classCerts = (await _db.EnvelopeListItems.AsNoTracking()
                .Where(i => i.Kind == EnvelopeListKind.RequiredCertification)
                .Select(i => new { i.JobEnvelope!.ClassProfileId, i.Text })
                .ToListAsync(ct))
            .GroupBy(i => i.ClassProfileId)
            .ToDictionary(g => g.Key, g => g.Select(i => LicenseKey(i.Text)).ToHashSet(StringComparer.Ordinal));

        var groups = new List<DepartmentGroup>();
        foreach (var byClass in members.GroupBy(m => m.UcJobCode))
        {
            if (!byCode.TryGetValue(byClass.Key, out var profile))
            {
                continue;
            }

            var clusters = Group(byClass.Select(m => new Member(m.Id, m.BusinessUnit, m.DepartmentName, m.DepartmentCode ?? "")));
            var mine = templates.Where(t => t.ClassProfileId == profile.Id).ToList();
            foreach (var c in clusters)
            {
                var template = mine.FirstOrDefault(t => Matches(c, t.BusinessUnit, t.Department));
                if (c.Ids.Count < MinJds && template == null)
                {
                    continue;
                }

                if (template != null)
                {
                    mine.Remove(template);
                }

                groups.Add(Describe(profile.Id, profile.Slug, profile.Title, profile.UcJobCode, c.BusinessUnit, c.Name, c.Ids.Count, template,
                    CommonLicenses(c.Ids, licenses, classCerts.GetValueOrDefault(profile.Id) ?? [])));
            }

            // A template whose JDs have since gone (removed or refiled) is still listed, to remove.
            foreach (var t in mine)
            {
                groups.Add(Describe(profile.Id, profile.Slug, profile.Title, profile.UcJobCode, t.BusinessUnit, t.Department, 0, t, []));
            }
        }

        // A template in a class with no JDs at all left.
        var listed = groups.Where(g => g.TemplateId != null).Select(g => g.TemplateId!.Value).ToHashSet();
        foreach (var t in templates.Where(t => !listed.Contains(t.Id)))
        {
            var p = profiles.FirstOrDefault(x => x.Id == t.ClassProfileId);
            if (p != null)
            {
                groups.Add(Describe(p.Id, p.Slug, p.Title, p.UcJobCode, t.BusinessUnit, t.Department, 0, t, []));
            }
        }

        return
        [
            .. groups
                .OrderBy(g => BusinessUnits.Order(g.BusinessUnit))
                .ThenBy(g => g.BusinessUnit, StringComparer.Ordinal)
                .ThenBy(g => g.Department, StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.ClassTitle, StringComparer.OrdinalIgnoreCase),
        ];
    }

    private static DepartmentGroup Describe(
        int profileId, string slug, string title, string code, string unit, string department, int count,
        DepartmentTemplate? template, List<string> licenses) => new()
    {
        ClassProfileId = profileId,
        Slug = slug,
        ClassTitle = title,
        UcJobCode = code,
        BusinessUnit = unit,
        Unit = BusinessUnits.Short(unit),
        UnitName = BusinessUnits.Name(unit),
        Department = department,
        Label = BusinessUnits.Label(unit, department),
        JdCount = count,
        Qualifies = count >= MinJds,
        CommonLicenses = licenses,
        TemplateId = template?.Id,
        TemplateJdCount = template?.JdCount,
        TemplateUpdatedAt = template?.UpdatedAt,
    };

    /// <summary>Licenses in at least half the group's JDs (two at least) that the class's envelope doesn't list. Three at most.</summary>
    private static List<string> CommonLicenses(List<int> ids, Dictionary<int, List<string>> licenses, HashSet<string> classCerts)
    {
        var seen = new Dictionary<string, (string Text, int Count)>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            foreach (var text in (licenses.GetValueOrDefault(id) ?? []).DistinctBy(LicenseKey))
            {
                var key = LicenseKey(text);
                if (key.Length == 0 || classCerts.Contains(key) || PersonalInfo.Remove(text).Removed > 0)
                {
                    continue;
                }

                seen[key] = (seen.TryGetValue(key, out var s) ? s.Text : text.Trim(), (s.Count) + 1);
            }
        }

        var needed = Math.Max(2, (ids.Count + 1) / 2);
        return [.. seen.Values.Where(v => v.Count >= needed).OrderByDescending(v => v.Count).Take(3).Select(v => v.Text)];
    }

    private static string LicenseKey(string text) =>
        string.Join(' ', text.ToLowerInvariant().Split((char[])[' ', '\t', '.', ',', ';', ':'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Build — or rebuild — the template for one department of one unit in a class, from its JDs as
    /// they are now. Several model calls when a provider is configured; without one, or when a call
    /// fails, the envelope is built deterministically as a class's would be.
    /// </summary>
    /// <exception cref="InvalidOperationException">No such class, or the group has too few JDs.</exception>
    public async Task<DepartmentTemplate> BuildAsync(int classProfileId, string businessUnit, string department, CancellationToken ct = default)
    {
        var profile = await _db.ClassProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.Id == classProfileId, ct)
                      ?? throw new InvalidOperationException("That class no longer exists.");

        var jds = await _db.JobDescriptions.AsNoTracking()
            .Where(j => j.UcJobCode == profile.UcJobCode)
            .Include(j => j.Responsibilities).ThenInclude(r => r.Duties)
            .Include(j => j.Qualifications)
            .AsSplitQuery()
            .ToListAsync(ct);

        var cluster = Group(jds.Select(j => new Member(j.Id, j.BusinessUnit, j.DepartmentName, j.DepartmentCode ?? "")))
            .FirstOrDefault(c => Matches(c, businessUnit, department));
        if (cluster == null || cluster.Ids.Count < MinJds)
        {
            throw new InvalidOperationException(
                $"{BusinessUnits.Label(businessUnit, department)} has {cluster?.Ids.Count ?? 0} job description(s) in {profile.Title}; a department template needs at least {MinJds}.");
        }

        var ids = cluster.Ids.ToHashSet();
        var records = jds.Where(j => ids.Contains(j.Id)).Select(j => j.ToHrtmsRecord()).ToList();
        var group = ProfileAggregator.Aggregate(records, profile.Slug);

        JobEnvelope envelope;
        EnvelopeSource source;
        if (_llm.HasApiKey)
        {
            try
            {
                var consolidated = await _consolidator.ConsolidateAsync(records, ct);
                group.ConsolidatedFunctions = consolidated.FunctionGroups;
                group.ConsolidatedQuals = [.. consolidated.Certifications, .. consolidated.MinQualifications];
                envelope = await _envelopes.SynthesizeAsync(group, ct);
                source = EnvelopeSource.Claude;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Department template synthesis failed for {Slug}; falling back to deterministic", profile.Slug);
                envelope = EnvelopeSynthesizer.Deterministic(group);
                source = EnvelopeSource.Deterministic;
            }
        }
        else
        {
            envelope = EnvelopeSynthesizer.Deterministic(group);
            source = EnvelopeSource.Deterministic;
        }

        QualificationRules.Apply(envelope);

        var unit = cluster.BusinessUnit;
        var existing = (await _db.DepartmentTemplates.Where(t => t.ClassProfileId == classProfileId).ToListAsync(ct))
            .FirstOrDefault(t => Matches(cluster, t.BusinessUnit, t.Department));
        var now = DateTimeOffset.UtcNow;
        if (existing == null)
        {
            existing = new DepartmentTemplate { ClassProfileId = classProfileId, CreatedAt = now };
            _db.DepartmentTemplates.Add(existing);
        }

        existing.BusinessUnit = unit;
        existing.Department = cluster.Name;
        existing.JdCount = cluster.Ids.Count;
        existing.EnvelopeJson = JsonSerializer.Serialize(envelope, Json);
        existing.EnvelopeSource = source;
        existing.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        return existing;
    }

    /// <summary>Remove a template. JDs written from it keep their text, and reopen on the class's envelope.</summary>
    public async Task<bool> RemoveAsync(int id, CancellationToken ct = default)
    {
        var template = await _db.DepartmentTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (template == null)
        {
            return false;
        }

        _db.DepartmentTemplates.Remove(template);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The template's envelope, read back.</summary>
    public static JobEnvelope EnvelopeOf(DepartmentTemplate template) =>
        JsonSerializer.Deserialize<JobEnvelope>(template.EnvelopeJson, Json) ?? new JobEnvelope();

    /// <summary>
    /// The class as a build from the template sees it: the template's envelope in place of the
    /// class's, every fixed attribute the class's own. The profile must be one loaded for this
    /// request (never a shared, cached one): it is changed in place.
    /// </summary>
    public static ClassProfile Apply(ClassProfile profile, DepartmentTemplate template)
    {
        profile.Envelope = EnvelopeOf(template);
        profile.EnvelopeSource = template.EnvelopeSource;
        return profile;
    }

    /// <summary>A class's templates, for its page: by unit (Med first), then department.</summary>
    public static async Task<List<DepartmentTemplateWire>> ForClassAsync(AppDbContext db, int classProfileId, CancellationToken ct = default) =>
        [
            .. (await db.DepartmentTemplates.AsNoTracking().Where(t => t.ClassProfileId == classProfileId).ToListAsync(ct))
                .OrderBy(t => BusinessUnits.Order(t.BusinessUnit))
                .ThenBy(t => t.BusinessUnit, StringComparer.Ordinal)
                .ThenBy(t => t.Department, StringComparer.OrdinalIgnoreCase)
                .Select(DepartmentTemplateWire.From),
        ];

    /// <summary>A template of this class, or null — a template of another class is never applied.</summary>
    public static Task<DepartmentTemplate?> FindAsync(AppDbContext db, ClassProfile profile, int id, CancellationToken ct = default) =>
        db.DepartmentTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.ClassProfileId == profile.Id, ct);
}
