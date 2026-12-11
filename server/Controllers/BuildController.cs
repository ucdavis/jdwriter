using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Server.Core.Ai;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Titles;
using Server.Core.Jd;
using Server.Core.Profiles;
using Server.Helpers;

namespace Server.Controllers;

/// <summary>
/// The wire shape: which class, plus the author's selections.
///
/// Composed rather than inherited because BuildInputs is sealed, and that is the right call — it is
/// a domain input, not a DTO base. The slug lives beside it rather than inside it, so the domain
/// type never carries a routing concern.
/// </summary>
public sealed class BuildRequest
{
    public string Slug { get; set; } = "";

    public string WorkingTitle { get; set; } = "";
    public string Department { get; set; } = "";

    /// <summary>The department's UCPath code; filled from the department picked, or entered.</summary>
    public string DepartmentCode { get; set; } = "";
    public List<JdKeyResponsibility> KeptResponsibilities { get; set; } = [];
    public List<string> KeptCerts { get; set; } = [];
    public List<string> KeptEducation { get; set; } = [];
    public List<string> KeptWorkExperience { get; set; } = [];
    public List<string> KeptMinKSA { get; set; } = [];
    public List<string> KeptPrefKSA { get; set; } = [];
    public List<string> KeptWorkEnvironment { get; set; } = [];
    public List<string> AddedItems { get; set; } = [];

    /// <summary>Standard items the author reworded, with the wording each replaced.</summary>
    public List<EditedItem> EditedItems { get; set; } = [];

    /// <summary>The author's own job summary; null (or the class's own wording) keeps the class's.</summary>
    public string? JobSummary { get; set; }

    public string Notes { get; set; } = "";
    public bool? Supervises { get; set; }
    public int? SupervisesCount { get; set; }
    public bool? Leads { get; set; }

    /// <summary>
    /// The saved JD this build session already wrote, from a previous assemble's response. When
    /// it is the caller's own, re-assembling updates it instead of saving another copy.
    /// </summary>
    public int? AuthoredJdId { get; set; }

    /// <summary>
    /// The build screen as the author left it (the client's own JSON), saved so the JD can be
    /// reopened and continued. Opaque to the server.
    /// </summary>
    public System.Text.Json.JsonElement? DraftState { get; set; }

    /// <summary>
    /// The department template being built from (<see cref="Server.Core.Domain.DepartmentTemplate"/>),
    /// or null for the class's own envelope. Every step — check, assembly, draft — then reads the
    /// template's envelope in place of the class's.
    /// </summary>
    public int? DepartmentTemplateId { get; set; }

    /// <summary>The draft state as text, or null when absent; throws when it is oversized.</summary>
    public string? DraftStateText()
    {
        if (DraftState is not { } state || state.ValueKind is System.Text.Json.JsonValueKind.Undefined or System.Text.Json.JsonValueKind.Null)
        {
            return null;
        }

        var text = state.GetRawText();
        return text.Length <= AuthoredJdStore.MaxDraftStateChars
            ? text
            : throw new ArgumentException("This draft is too large to save.");
    }

    public BuildInputs ToInputs() => new()
    {
        WorkingTitle = WorkingTitle,
        Department = Department,
        DepartmentCode = DepartmentCode.Trim(),
        KeptResponsibilities = KeptResponsibilities,
        KeptCerts = KeptCerts,
        KeptEducation = KeptEducation,
        KeptWorkExperience = KeptWorkExperience,
        KeptMinKSA = KeptMinKSA,
        KeptPrefKSA = KeptPrefKSA,
        KeptWorkEnvironment = KeptWorkEnvironment,
        AddedItems = AddedItems,
        EditedItems = EditedItems,
        // Its original is filled in from the class, which only the server knows for certain.
        SummaryEdit = string.IsNullOrWhiteSpace(JobSummary) ? null : new EditedItem { Text = JobSummary },
        Notes = Notes,
        Supervises = Supervises,
        SupervisesCount = SupervisesCount,
        Leads = Leads,
    };
}

/// <summary>The guided build: envelope check, then assembly with its compliance audit trail.</summary>
[ApiController]
[Route("api/build")]
[Authorize(Roles = AppRoles.Author)]
public class BuildController : ApiControllerBase
{
    private readonly IJdAssembler _assembler;
    private readonly IClassProfileRepository _profiles;
    private readonly AppDbContext _db;
    private readonly IStructuredLlm _llm;
    private readonly AuthoredJdStore _saved;
    private readonly EnvelopeCheckCache _checks;

    public BuildController(
        IJdAssembler assembler,
        IClassProfileRepository profiles,
        AppDbContext db,
        IStructuredLlm llm,
        AuthoredJdStore saved,
        EnvelopeCheckCache checks)
    {
        _assembler = assembler;
        _profiles = profiles;
        _db = db;
        _llm = llm;
        _saved = saved;
        _checks = checks;
    }

    /// <summary>
    /// Departments to suggest as an author types one: those the corpus and finished JDs name, in
    /// readable case. Suggestions only; a department not on the list is still accepted.
    /// </summary>
    [HttpGet("departments")]
    public async Task<IActionResult> Departments([FromServices] IMemoryCache cache, CancellationToken ct) =>
        Ok(new
        {
            // Every author's build page asks for it; a new department can wait a few minutes.
            departments = await cache.GetOrCreateAsync("jd-departments", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
                return Server.Core.Jd.Departments.ListAsync(_db, ct);
            }),
        });

    /// <summary>
    /// Do the author's additions still belong in this class?
    ///
    /// The check polices ADDITIONS only, and is skipped outright when there are none — an author
    /// who merely drops standard duties has not left the envelope, and charging them a model call
    /// to hear so would be both slow and pointless.
    /// </summary>
    [HttpPost("check")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(WebHardening.ModelPolicy)]
    public async Task<IActionResult> Check(BuildRequest body, CancellationToken ct)
    {
        var tooLarge = RequestLimits.Build(body);
        if (tooLarge is not null)
        {
            return BadRequest(new { message = tooLarge });
        }

        var (profile, missing) = await ProfileAsync(body, ct);
        if (profile is null)
        {
            return missing!;
        }

        if (!_assembler.HasAdditions(Inputs(profile, body)))
        {
            return Ok(new EnvelopeCheck
            {
                Verdict = EnvelopeVerdict.InEnvelope,
                Rationale = "Nothing was added, so this stays inside the class envelope.",
            });
        }

        if (!_llm.HasApiKey)
        {
            return StatusCode(503, new { message = "The envelope check is unavailable — no API key is configured." });
        }

        // Peer classes are supplied so an out-of-envelope verdict can route to a REAL neighbouring
        // class by index, rather than naming one the catalogue may not contain.
        var others = await _profiles.GetDescriptorsAsync(body.Slug, ct);
        var inputs = Inputs(profile, body);
        var check = await _assembler.CheckEnvelopeAsync(profile, inputs, others, ct);
        _checks.Remember(CheckKey(body), inputs, check.Verdict);
        return Ok(check);
    }

    /// <summary>
    /// Is there a class that fits this build better than its own? Asked on demand from the envelope
    /// check, whatever its verdict. One model call over the class catalog; staying put is an answer.
    /// </summary>
    [HttpPost("better-fit")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(WebHardening.ModelPolicy)]
    public async Task<IActionResult> BetterFit(BuildRequest body, CancellationToken ct)
    {
        var tooLarge = RequestLimits.Build(body);
        if (tooLarge is not null)
        {
            return BadRequest(new { message = tooLarge });
        }

        var (profile, missing) = await ProfileAsync(body, ct);
        if (profile is null)
        {
            return missing!;
        }

        if (!_llm.HasApiKey)
        {
            return StatusCode(503, new { message = "Looking for a better fit is unavailable — no AI provider is configured." });
        }

        var others = await _profiles.GetDescriptorsAsync(body.Slug, ct);
        return Ok(await _assembler.FindBetterFitAsync(profile, Inputs(profile, body), others, ct));
    }

    /// <summary>
    /// Save the build as a draft without assembling it: instant, no model, no provider needed,
    /// always a Draft and never in the corpus. Reopen it later with "Continue editing".
    /// </summary>
    [HttpPost("draft")]
    public async Task<IActionResult> SaveDraft(BuildRequest body, CancellationToken ct)
    {
        var tooLarge = RequestLimits.Build(body);
        if (tooLarge is not null)
        {
            return BadRequest(new { message = tooLarge });
        }

        var (profile, missing) = await ProfileAsync(body, ct);
        if (profile is null)
        {
            return missing!;
        }

        try
        {
            var id = await _saved.SaveDraftAsync(
                Inputs(profile, body), profile, await User.IdAsync(_db, ct), body.AuthoredJdId, body.DraftStateText(), ct,
                body.DepartmentTemplateId);
            return Ok(new { authoredJdId = id });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("assemble")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(WebHardening.ModelPolicy)]
    public async Task<IActionResult> Assemble(BuildRequest body, CancellationToken ct)
    {
        var tooLarge = RequestLimits.Build(body);
        if (tooLarge is not null)
        {
            return BadRequest(new { message = tooLarge });
        }

        var (profile, missing) = await ProfileAsync(body, ct);
        if (profile is null)
        {
            return missing!;
        }

        // A finished JD names its department: HR routes and files it by department. Drafts may be
        // saved without one; assembling cannot.
        if (string.IsNullOrWhiteSpace(body.Department))
        {
            return BadRequest(new { message = "Department is required." });
        }

        var code = Server.Core.Titles.TitleCodeIndex.Pad(profile.UcJobCode);
        var ctRow = await _db.CtTitles.AsNoTracking().FirstOrDefaultAsync(c => c.UcJobCode == code, ct);
        var supervision = Supervision.Problem(profile, body.Supervises, body.SupervisesCount, ctRow);
        if (supervision is not null)
        {
            return BadRequest(new { message = supervision });
        }

        var inputs = Inputs(profile, body);

        // An unchanged build needs no model at all, so only a changed one needs a provider.
        if (!JdAssembler.IsUnchanged(profile, inputs) && !_llm.HasApiKey)
        {
            return StatusCode(503, new { message = "Assembly is unavailable — no AI provider is configured." });
        }

        // Rules live in the database so HR can change policy language without a deployment.
        var rules = await _db.ComplianceRules.AsNoTracking().ToListAsync(ct);

        var assembled = await _assembler.AssembleAsync(profile, inputs, rules, ct);

        // Every assembly is saved — as a Draft until the time totals exactly 100%. It is also
        // returned even when it cannot be published: the author has to SEE the draft in order to
        // decide where the unallocated time should go.
        string? draftState;
        try
        {
            draftState = body.DraftStateText();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }

        assembled.AuthoredJdId = await _saved.SaveAsync(
            assembled, inputs, profile, await User.IdAsync(_db, ct), body.AuthoredJdId, ct, draftState, body.DepartmentTemplateId);

        // The verdict is the server's own. Nothing added: nothing for the check to judge. Otherwise
        // reuse the check step's verdict, or run the check if it is not to hand.
        EnvelopeVerdict verdict;
        if (!_assembler.HasAdditions(inputs))
        {
            verdict = Server.Core.Jd.EnvelopeVerdict.InEnvelope;
        }
        else
        {
            verdict = _checks.Recall(CheckKey(body), inputs)
                      ?? (await _assembler.CheckEnvelopeAsync(
                          profile, inputs, await _profiles.GetDescriptorsAsync(profile.Slug, ct), ct)).Verdict;
        }

        await _saved.SyncCorpusAsync(assembled.AuthoredJdId.Value, assembled, inputs, profile, verdict, ct);
        return Ok(assembled);
    }

    /// <summary>
    /// The class the build is for, with the department template's envelope in its place when the
    /// build names one. A template of another class, or one since removed, is refused rather than
    /// quietly swapped for the class's envelope: the author's kept items were chosen from it.
    /// </summary>
    private async Task<(ClassProfile? Profile, IActionResult? Missing)> ProfileAsync(BuildRequest body, CancellationToken ct)
    {
        var profile = await _profiles.GetBySlugAsync(body.Slug, ct);
        if (profile is null)
        {
            return (null, NotFound(new { message = $"No class found for “{body.Slug}”." }));
        }

        if (body.DepartmentTemplateId != null)
        {
            var template = await DepartmentTemplates.FindAsync(_db, profile, body.DepartmentTemplateId.Value, ct);
            if (template is null)
            {
                return (null, NotFound(new { message = "That department template no longer exists. Reload the page to continue from the class's template." }));
            }

            DepartmentTemplates.Apply(profile, template);
        }

        return (profile, null);
    }

    /// <summary>A verdict is remembered per envelope: the class's, or one department template's.</summary>
    private static string CheckKey(BuildRequest body) =>
        body.DepartmentTemplateId == null ? body.Slug : $"{body.Slug}#department-{body.DepartmentTemplateId}";

    /// <summary>The build as submitted, with anything sent as "kept" that is not in the envelope declared as added.</summary>
    private static BuildInputs Inputs(ClassProfile profile, BuildRequest body) =>
        JdAssembler.WithUndeclaredAdditions(profile, body.ToInputs());
}
