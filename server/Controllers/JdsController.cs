using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Jd;
using Server.Helpers;

namespace Server.Controllers;

/// <summary>
/// Saved JDs. An author sees their own; an admin can see everyone's. Every assembly is saved by
/// <see cref="BuildController.Assemble"/>, so there is no create endpoint here.
/// </summary>
[ApiController]
[Route("api/jds")]
[Authorize(Roles = AppRoles.Author)]
public class JdsController : ApiControllerBase
{
    private readonly AuthoredJdStore _store;
    private readonly AppDbContext _db;

    public JdsController(AuthoredJdStore store, AppDbContext db)
    {
        _store = store;
        _db = db;
    }

    /// <summary>
    /// The caller's saved JDs, newest first. <c>?scope=all</c> lists everyone's and is admin-only.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? scope, CancellationToken ct)
    {
        if (scope == "all")
        {
            if (!User.IsInRole(AppRoles.Admin))
            {
                return Forbid();
            }

            return Ok(new { jds = await _store.ListAsync(null, ct) });
        }

        var me = await User.IdAsync(_db, ct);
        return Ok(new { jds = me == null ? [] : await _store.ListAsync(me, ct) });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct)
    {
        var found = await _store.GetAsync(id, ct);
        // Someone else's JD reads as not found rather than forbidden, so ids cannot be probed.
        if (found == null || !await MayReadAsync(found.Value.OwnerId, ct))
        {
            return NotFound(new { message = "That job description was not found." });
        }

        var jd = found.Value.Jd;
        var mine = found.Value.OwnerId != null && found.Value.OwnerId == await User.IdAsync(_db, ct);
        if (!mine)
        {
            // Whether and how an author shares is theirs alone; an admin reading it sees neither.
            jd.ShareKey = null;
        }

        jd.CanShare = mine && JdSharing.CanShare(jd.Status, jd.Assembled, jd.DraftState != null);
        return Ok(jd);
    }

    /// <summary>
    /// The JD as a Word document — the same sections as the PDF. Same access as reading it, and
    /// refused while time is unallocated, as the PDF is: a .docx that looks final but is not
    /// publishable would travel further than the screen that says so.
    /// </summary>
    [HttpGet("{id:int}/docx")]
    public async Task<IActionResult> Docx(int id, CancellationToken ct)
    {
        var (jd, refusal) = await PublishableAsync(id, ct);
        return refusal ?? File(
            JdDocx.Build(jd!),
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            JdDocx.FileName(jd!));
    }

    /// <summary>
    /// The JD as JDWriter hands it to the workforce management tool (format jdwriter.jd, version 1;
    /// docs/WFM-HANDOFF.md). WFM fetches this from the user's browser on the same host, so the
    /// user's own JDWriter session authorizes it and the usual access rule applies.
    /// </summary>
    [HttpGet("{id:int}/handoff")]
    public async Task<IActionResult> Handoff(int id, CancellationToken ct)
    {
        var (jd, refusal) = await PublishableAsync(id, ct);
        return refusal ?? Ok(JdHandoffBuilder.Build(jd!, AppBaseUrl(), DateTimeOffset.UtcNow));
    }

    /// <summary>The JD as Markdown, for the HR package. Same sections and order as the PDF and Word file.</summary>
    [HttpGet("{id:int}/markdown")]
    public async Task<IActionResult> Markdown(int id, CancellationToken ct)
    {
        var (jd, refusal) = await PublishableAsync(id, ct);
        if (refusal is not null)
        {
            return refusal;
        }

        var name = Path.ChangeExtension(JdDocx.FileName(jd!), ".md");
        return File(System.Text.Encoding.UTF8.GetBytes(JdHandoffBuilder.Markdown(jd!)), "text/markdown; charset=utf-8", name);
    }

    /// <summary>
    /// A JD the caller may read and that is finished. Someone else's reads as not found rather than
    /// forbidden, so ids cannot be probed; one with unallocated time is refused, because every copy
    /// of a JD that leaves the app should be one that could be published.
    /// </summary>
    private async Task<(SavedJd? Jd, IActionResult? Refusal)> PublishableAsync(int id, CancellationToken ct)
    {
        var found = await _store.GetAsync(id, ct);
        if (found == null || !await MayReadAsync(found.Value.OwnerId, ct))
        {
            return (null, NotFound(new { message = "That job description was not found." }));
        }

        var jd = found.Value.Jd;
        if (!jd.CanPublish)
        {
            return (null, BadRequest(new { message = $"{jd.UnallocatedPct}% of time is unallocated, so this JD is not publishable yet." }));
        }

        return (jd, null);
    }

    /// <summary>
    /// The JD's author, or an admin. Null never matches null: a JD whose owner was deleted is not
    /// readable by a caller who has no user record.
    /// </summary>
    private async Task<bool> MayReadAsync(int? ownerId, CancellationToken ct)
    {
        if (User.IsInRole(AppRoles.Admin))
        {
            return true;
        }

        var me = await User.IdAsync(_db, ct);
        return me != null && ownerId == me;
    }

    /// <summary>
    /// Share one of your finished JDs by link (<see cref="JdSharing"/>). Anyone else's JD — admins'
    /// included — reads as not found: only its author decides to share it.
    /// </summary>
    [HttpPost("{id:int}/share")]
    public async Task<IActionResult> Share(int id, CancellationToken ct)
    {
        var (outcome, key) = await JdSharing.ShareAsync(_db, id, await User.IdAsync(_db, ct), ct);
        return outcome switch
        {
            ShareOutcome.Shared => Ok(new { shareKey = key }),
            ShareOutcome.NotFinished => BadRequest(new { message = "Only a finished JD can be shared. Finish it first, then share it." }),
            _ => NotFound(new { message = "That job description was not found." }),
        };
    }

    /// <summary>Stop sharing one of your JDs: its link stops working.</summary>
    [HttpDelete("{id:int}/share")]
    public async Task<IActionResult> StopSharing(int id, CancellationToken ct) =>
        await JdSharing.StopAsync(_db, id, await User.IdAsync(_db, ct), ct)
            ? Ok(new { ok = true })
            : NotFound(new { message = "That job description was not found." });

    /// <summary>A JD someone shared with you: its text, to read and work from.</summary>
    [HttpGet("shared/{key:guid}")]
    public async Task<IActionResult> Shared(Guid key, CancellationToken ct)
    {
        var preview = await JdSharing.PreviewAsync(_db, key, ct);
        return preview == null ? NotFound(new { message = SharedGone }) : Ok(preview);
    }

    /// <summary>Work from a shared JD: a copy saved as your own draft, to open at /class/{slug}?draft={id}.</summary>
    [HttpPost("shared/{key:guid}/copy")]
    public async Task<IActionResult> CopyShared(Guid key, CancellationToken ct)
    {
        var copy = await JdSharing.CopyAsync(_db, key, await User.IdAsync(_db, ct), ct);
        return copy == null
            ? NotFound(new { message = SharedGone })
            : Ok(new { authoredJdId = copy.Value.Id, slug = copy.Value.Slug });
    }

    private const string SharedGone = "This link no longer works — the JD's author may have stopped sharing it.";

    /// <summary>JDWriter's absolute root as this request reached it, mount point included.</summary>
    private string AppBaseUrl() => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

    /// <summary>Delete one of your saved JDs (an admin may delete any). 404 for anyone else's.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var deleted = await _store.DeleteAsync(id, await User.IdAsync(_db, ct), User.IsInRole(AppRoles.Admin), ct);
        return deleted
            ? Ok(new { ok = true })
            : NotFound(new { message = "That job description was not found." });
    }
}
