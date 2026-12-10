using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Ingest;

namespace Server.Core.Jd;

/// <summary>What a shared JD shows to someone opening its link: the JD's text, nothing about its author.</summary>
public sealed class SharedJdPreview
{
    public string Slug { get; set; } = "";
    public string ClassTitle { get; set; } = "";
    public string UcJobCode { get; set; } = "";
    public string WorkingTitle { get; set; } = "";
    public string Department { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<SharedJdResponsibility> Responsibilities { get; set; } = [];
    public List<SharedJdSection> Sections { get; set; } = [];
}

public sealed class SharedJdResponsibility
{
    public string FunctionName { get; set; } = "";
    public int Pct { get; set; }
    public List<string> Duties { get; set; } = [];
}

public sealed class SharedJdSection
{
    public string Label { get; set; } = "";
    public List<string> Items { get; set; } = [];
}

public enum ShareOutcome
{
    Shared,
    NotFound,
    NotFinished,
}

/// <summary>
/// An author shares one of their finished JDs by link, so a colleague can write from it (decided
/// 2026-12-10). A JD in a class's list needs no sharing — every author can already see it, and its
/// link is /class/{slug}?jd={id} — so this is for the author's own JD that isn't there.
///
/// A share is a random key on the JD, made by its author and removed when they stop sharing; the
/// link then stops working. Only a finished (Ready) JD can be shared: a draft is private and
/// unchecked. Whoever opens the link must still be an approved author.
///
/// Opening it shows the JD's text and never its author, notes to HR or audit trail. Working from it
/// copies it as the reader's own draft — the original is never edited by anyone else. Authored JDs
/// are outside the save-time cleaning (<see cref="PersonalInfo"/>), so everything shown or copied
/// here is cleaned on the way out, and the author's notes to HR are not copied at all.
/// </summary>
public static class JdSharing
{
    /// <summary>Share the author's own finished JD. The same key comes back if it is already shared.</summary>
    public static async Task<(ShareOutcome Outcome, Guid? Key)> ShareAsync(AppDbContext db, int id, int? userId, CancellationToken ct = default)
    {
        var jd = await Own(db, id, userId, ct);
        if (jd == null)
        {
            return (ShareOutcome.NotFound, null);
        }

        if (!CanShare(jd.Status, jd.AssembledAt != null, jd.DraftState != null))
        {
            return (ShareOutcome.NotFinished, null);
        }

        jd.ShareKey ??= Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        return (ShareOutcome.Shared, jd.ShareKey);
    }

    /// <summary>
    /// Finished, and reopenable in the builder: a JD saved before drafts were kept can't be worked
    /// from, so it can't be shared.
    /// </summary>
    public static bool CanShare(AuthoredJdStatus status, bool assembled, bool hasDraftState) =>
        status == AuthoredJdStatus.Ready && assembled && hasDraftState;

    /// <summary>Stop sharing: the link stops working. False when it isn't the caller's JD.</summary>
    public static async Task<bool> StopAsync(AppDbContext db, int id, int? userId, CancellationToken ct = default)
    {
        var jd = await Own(db, id, userId, ct);
        if (jd == null)
        {
            return false;
        }

        jd.ShareKey = null;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public static async Task<SharedJdPreview?> PreviewAsync(AppDbContext db, Guid key, CancellationToken ct = default)
    {
        var a = await Shared(db, key, ct);
        if (a == null)
        {
            return null;
        }

        List<string> Items(AuthoredJdListKind kind) =>
            [.. a.Items.Where(i => i.Kind == kind).OrderBy(i => i.Ordinal).Select(i => Clean(i.Text))];

        (string Label, AuthoredJdListKind Kind)[] sections =
        [
            ("Licenses and certifications", AuthoredJdListKind.LicensesCertifications),
            ("Education", AuthoredJdListKind.Education),
            ("Work experience", AuthoredJdListKind.WorkExperience),
            ("Minimum knowledge, skills and abilities", AuthoredJdListKind.MinKsa),
            ("Preferred knowledge, skills and abilities", AuthoredJdListKind.PrefKsa),
            ("Conditions of employment", AuthoredJdListKind.ConditionOfEmployment),
            ("Work environment", AuthoredJdListKind.WorkEnvironment),
            ("Physical requirements", AuthoredJdListKind.PhysicalRequirement),
        ];

        return new SharedJdPreview
        {
            Slug = a.ClassProfile?.Slug ?? "",
            ClassTitle = a.ClassProfile?.Title ?? a.Title,
            UcJobCode = a.UcJobCode,
            WorkingTitle = Clean(a.WorkingTitle.Length > 0 ? a.WorkingTitle : a.Title),
            Department = Clean(a.Department),
            Summary = Clean(a.JobSummary),
            Responsibilities =
            [
                .. a.KeyResponsibilities.OrderBy(r => r.Ordinal).Select(r => new SharedJdResponsibility
                {
                    FunctionName = Clean(r.FunctionName),
                    Pct = r.PctTime,
                    Duties = [.. r.Duties.OrderBy(d => d.Ordinal).Select(d => Clean(d.Text))],
                }),
            ],
            Sections =
            [
                .. sections
                    .Select(s => new SharedJdSection { Label = s.Label, Items = Items(s.Kind) })
                    .Where(s => s.Items.Count > 0),
            ],
        };
    }

    /// <summary>
    /// A copy of the shared JD as the caller's own draft, to open at /class/{slug}?draft={id}. Null
    /// when the link no longer works.
    /// </summary>
    public static async Task<(int Id, string Slug)?> CopyAsync(AppDbContext db, Guid key, int? userId, CancellationToken ct = default)
    {
        var a = await Shared(db, key, ct);
        if (a == null || a.ClassProfile == null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var copy = new AuthoredJd
        {
            ClassProfileId = a.ClassProfileId,
            Title = a.Title,
            WorkingTitle = Clean(a.WorkingTitle),
            Department = Clean(a.Department),
            UcJobCode = a.UcJobCode,
            SalaryGrade = a.SalaryGrade,
            FlsaStatus = a.FlsaStatus,
            BargainingUnit = a.BargainingUnit,
            Supervises = a.Supervises,
            SupervisesCount = a.SupervisesCount,
            Leads = a.Leads,
            JobSummary = Clean(a.JobSummary),
            SummaryEdited = a.SummaryEdited,
            CreatedByUserId = userId,
            CreatedAt = now,
            UpdatedAt = now,
            Status = AuthoredJdStatus.Draft,
            UnallocatedPct = a.UnallocatedPct,
            Notes = "",
            EnvelopeSource = a.EnvelopeSource,
            DraftState = CleanDraftState(a.DraftState),
            InCorpus = false,
            CorpusNote = "Draft — not assembled yet, so not in the corpus.",
            KeyResponsibilities =
            [
                .. a.KeyResponsibilities.Select(r => new AuthoredJdResponsibility
                {
                    Ordinal = r.Ordinal,
                    FunctionName = Clean(r.FunctionName),
                    PctTime = r.PctTime,
                    Duties = [.. r.Duties.Select(d => new AuthoredJdDuty { Ordinal = d.Ordinal, Text = Clean(d.Text) })],
                }),
            ],
            Items =
            [
                .. a.Items.Select(i => new AuthoredJdListItem { Kind = i.Kind, Ordinal = i.Ordinal, Text = Clean(i.Text) }),
            ],
        };

        db.AuthoredJds.Add(copy);
        await db.SaveChangesAsync(ct);
        return (copy.Id, a.ClassProfile.Slug);
    }

    private static Task<AuthoredJd?> Own(AppDbContext db, int id, int? userId, CancellationToken ct) =>
        userId == null
            ? Task.FromResult<AuthoredJd?>(null)
            : db.AuthoredJds.FirstOrDefaultAsync(a => a.Id == id && a.CreatedByUserId == userId, ct);

    /// <summary>A JD shared under this key and still finished; a JD reopened as a draft stops being readable.</summary>
    private static Task<AuthoredJd?> Shared(AppDbContext db, Guid key, CancellationToken ct) =>
        db.AuthoredJds.AsNoTracking()
            .Include(a => a.ClassProfile)
            .Include(a => a.KeyResponsibilities).ThenInclude(r => r.Duties)
            .Include(a => a.Items)
            .AsSplitQuery()
            .FirstOrDefaultAsync(a => a.ShareKey == key && a.Status == AuthoredJdStatus.Ready, ct);

    private static string Clean(string text) => PersonalInfo.Remove(text).Text;

    /// <summary>The builder's saved screen, with every string cleaned and the notes to HR left behind.</summary>
    public static string? CleanDraftState(string? json)
    {
        if (json == null)
        {
            return null;
        }

        var root = JsonNode.Parse(json);
        if (root is JsonObject obj && obj.ContainsKey("notes"))
        {
            obj["notes"] = "";
        }

        CleanStrings(root);
        return root?.ToJsonString();
    }

    /// <summary>Cleans every string value in place; a node is never moved, only a string replaced.</summary>
    private static void CleanStrings(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var name in obj.Select(p => p.Key).ToList())
            {
                var child = obj[name];
                if (child is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    obj[name] = Clean(text);
                }
                else
                {
                    CleanStrings(child);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            for (var i = 0; i < arr.Count; i++)
            {
                var child = arr[i];
                if (child is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    arr[i] = Clean(text);
                }
                else
                {
                    CleanStrings(child);
                }
            }
        }
    }
}
