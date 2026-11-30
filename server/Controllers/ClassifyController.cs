using Server.Helpers;
using Server.Core.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Server.Core.Ai;
using Server.Core.Domain;
using Server.Core.Ingest;
using Server.Core.Intake;
using Server.Core.Jd;
using Server.Core.Profiles;
using Server.Core.Titles;

namespace Server.Controllers;

/// <summary>
/// A unit already has a written description and wants to know where it classifies.
///
/// The unit's proposed code is not part of this request at all: a model shown the classification
/// the unit wants ratifies it, which makes the confidence number meaningless. It is argued
/// afterwards, in its own request (<see cref="ClassifyProposedRequest"/>), once the ranking is
/// settled — which also keeps each request well inside the campus proxy's time limit.
/// </summary>
public sealed record ClassifyRequest(string Description);

/// <summary>
/// The unit's proposed code, assessed against the description already ranked: its distilled
/// reading, and the class the ranking chose (<paramref name="OurPick"/>) to compare with.
/// </summary>
public sealed record ClassifyProposedRequest(DistilledJd Distilled, string ProposedCode, string OurPick);

/// <summary>
/// Start a JD in <paramref name="Slug"/> from the description just classified. The distilled form is
/// the one the classify response returned, sent back as-is so the document is not read twice.
/// </summary>
public sealed record ClassifyStartRequest(string Slug, DistilledJd Distilled);

[ApiController]
[Route("api/classify")]
[Authorize(Roles = AppRoles.Author)]
public class ClassifyController : ApiControllerBase
{
    private const long MaxUploadBytes = 20 * 1024 * 1024;

    private readonly IDescriptionClassifier _classifier;
    private readonly IClassProfileRepository _profiles;
    private readonly ITitleCodeService _titleCodes;
    private readonly IStructuredLlm _llm;
    private readonly ClassifySubmissions _submissions;
    private readonly IFitRewriter _rewriter;
    private readonly AuthoredJdStore _saved;
    private readonly AppDbContext _db;
    private readonly ILogger<ClassifyController> _logger;

    public ClassifyController(
        IDescriptionClassifier classifier,
        IClassProfileRepository profiles,
        ITitleCodeService titleCodes,
        IStructuredLlm llm,
        ClassifySubmissions submissions,
        IFitRewriter rewriter,
        AuthoredJdStore saved,
        AppDbContext db,
        ILogger<ClassifyController> logger)
    {
        _classifier = classifier;
        _profiles = profiles;
        _titleCodes = titleCodes;
        _llm = llm;
        _submissions = submissions;
        _rewriter = rewriter;
        _saved = saved;
        _db = db;
        _logger = logger;
    }

    [HttpPost]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(WebHardening.ModelPolicy)]
    public async Task<IActionResult> Classify(ClassifyRequest body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Description))
        {
            return BadRequest(new { message = "Paste or upload a description before classifying." });
        }

        var tooLong = RequestLimits.Description(body.Description);
        if (tooLong is not null)
        {
            return BadRequest(new { message = tooLong });
        }

        if (!_llm.HasApiKey)
        {
            return StatusCode(503, new { message = "Classification is unavailable — no API key is configured." });
        }

        // Personal details are removed before the description reaches the AI or the corpus, and
        // only the cleaned text is used from here on.
        var cleaned = PersonalInfo.Remove(body.Description);

        var profiles = await _profiles.GetAllAsync(ct);
        var result = await _classifier.ClassifyAsync(cleaned.Text, profiles, proposedCode: null, ct);
        result.PersonalInfoRemoved = cleaned.Removed;

        // Site classes (Health Center, Student Health) are labelled, and a match's site twins named.
        var titles = await _titleCodes.GetAsync(ct);
        var classes = Sites.ClassesByCode(profiles.Select(p => (p.UcJobCode, p.Slug, p.Title)));
        foreach (var m in result.Matches)
        {
            m.Site = Sites.SiteOf(m.Title);
            m.SiteTwins = Sites.TwinsOf(m.Title, m.UcJobCode, titles, classes);
        }

        // Every submission is filed into the corpus. Filing is bookkeeping, so it must never cost
        // the person their classification: a failure is logged and the result returned regardless.
        try
        {
            result.FiledUnder = await _submissions.FileAsync(cleaned.Text, result, await User.IdAsync(_db, ct), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not file a classify submission into the corpus.");
        }

        return Ok(result);
    }

    /// <summary>
    /// The unit's proposed code, argued after the ranking and compared with it. The page asks for it
    /// once the ranking has come back; the ranking never saw the code.
    /// </summary>
    [HttpPost("proposed")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(WebHardening.ModelPolicy)]
    public async Task<IActionResult> Proposed(ClassifyProposedRequest body, CancellationToken ct)
    {
        var problem = RequestLimits.Distilled(body.Distilled);
        if (problem is not null)
        {
            return BadRequest(new { message = problem });
        }

        var code = (body.ProposedCode ?? "").Trim();
        var pick = (body.OurPick ?? "").Trim();
        if (code.Length == 0 || code.Length > 20 || pick.Length == 0 || pick.Length > 200)
        {
            return BadRequest(new { message = "Send the proposed job code and the class the description classified as." });
        }

        if (!_llm.HasApiKey)
        {
            return StatusCode(503, new { message = "Classification is unavailable — no API key is configured." });
        }

        var profiles = await _profiles.GetAllAsync(ct);
        return Ok(new { proposed = await _classifier.AssessProposedAsync(body.Distilled, code, profiles, pick, ct) });
    }

    /// <summary>
    /// Begin a JD in a recommended class from the description that was classified: the class's
    /// standard as the frame, the description's own work merged into it. The same mapping as
    /// "Rewrite to fit" — one model call that places the description's work in the class's functions
    /// by index; the text is the standard's and the description's, the % time is computed — saved as
    /// a draft the author opens in the build screen, where the envelope check polices what came in.
    /// </summary>
    [HttpPost("start-jd")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(WebHardening.ModelPolicy)]
    public async Task<IActionResult> StartJd(ClassifyStartRequest body, CancellationToken ct)
    {
        var problem = RequestLimits.Distilled(body.Distilled);
        if (problem is not null)
        {
            return BadRequest(new { message = problem });
        }

        var profile = await _profiles.GetBySlugAsync(body.Slug, ct);
        if (profile is null)
        {
            return NotFound(new { message = $"No class found for “{body.Slug}”." });
        }

        if (!_llm.HasApiKey)
        {
            return StatusCode(503, new { message = "Starting a JD from a description is unavailable — no AI provider is configured." });
        }

        FitRewrite rewrite;
        try
        {
            rewrite = await _rewriter.RewriteAsync(profile, ClassifySubmissions.ToJobDescription(body.Distilled), RewriteMode.KeepSpecifics, ct);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (StructuredLlmException ex) when (ex is not StructuredLlmBusyException)
        {
            // The provider's own error text can name deployments or configuration; it is logged, and
            // the author gets a message that is useful without it.
            _logger.LogWarning(ex, "Model call failed while rewriting to fit");
            return StatusCode(502, new { message = "Starting a JD could not be completed — the AI service did not return a usable answer. Try again in a moment." });
        }

        var id = await _saved.SaveDraftAsync(rewrite.Inputs, profile, await User.IdAsync(_db, ct), null, rewrite.DraftState, ct);
        return Ok(new
        {
            authoredJdId = id,
            slug = profile.Slug,
            title = profile.Title,
            rewrite.KeptFunctions,
            rewrite.DroppedFunctions,
            rewrite.CarriedDuties,
            rewrite.MatchedDuties,
            rewrite.Outside,
        });
    }

    /// <summary>
    /// Pull text out of an uploaded document. Deterministic — never a model call — and it
    /// deliberately does NOT classify: the text lands in the textarea so a mangled PDF can be fixed
    /// before it costs an API call.
    /// </summary>
    [HttpPost("extract")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(WebHardening.ModelPolicy)]
    [RequestSizeLimit(MaxUploadBytes)]
    public async Task<IActionResult> Extract(CancellationToken ct)
    {
        var file = (await UploadsAsync(MaxUploadBytes, ct)).FirstOrDefault();
        if (file is null || file.Bytes.Length == 0)
        {
            return BadRequest(new { message = "Choose a file to upload." });
        }

        Extraction extraction;
        try
        {
            extraction = TextExtractor.Extract(file.Bytes, file.Name, file.ContentType);
        }
        catch (ExtractionException ex)
        {
            // These messages name the remedy — convert the format, OCR the scan, paste the text —
            // so they are written for the user and surfaced verbatim.
            return BadRequest(new { message = ex.Message });
        }

        // Resolve the proposed code here rather than in the extractor, which is kept free of the
        // database so the whole dispatch layer stays testable without one.
        object? proposed = null;
        if (!string.IsNullOrEmpty(extraction.ProposedCode))
        {
            var index = await _titleCodes.GetAsync(ct);
            var hit = index.FindByCode(extraction.ProposedCode);
            var padded = TitleCodeIndex.Pad(extraction.ProposedCode);
            var ingested = (await _profiles.GetAllAsync(ct))
                .Any(p => TitleCodeIndex.Pad(p.UcJobCode) == padded);

            // `ingested` is the difference between "we disagree with you" and "we could not have
            // agreed": the classifier can only return classes it has ingested.
            proposed = new { code = extraction.ProposedCode, title = hit?.Title ?? "", ingested };
        }

        // The text goes back into the page's text box, so it is cleaned before it leaves: what the
        // author sees is exactly what Classify will send.
        var cleaned = PersonalInfo.Remove(extraction.Text);
        var note = cleaned.Removed == 0
            ? extraction.Note
            : $"{extraction.Note} {PersonalInfo.Note(cleaned.Removed)}".Trim();

        return Ok(new
        {
            text = cleaned.Text,
            kind = extraction.Kind.ToString().ToLowerInvariant(),
            filename = extraction.Filename,
            note,
            proposed,
        });
    }
}
