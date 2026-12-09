using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Server.Core.Ai;
using Server.Core.Data;
using Server.Core.Domain;

namespace Server.Controllers;

/// <summary>A model's price per million tokens; both null to go back to the default.</summary>
public sealed record AiPriceRequest(string Model, decimal? InputPerMillion, decimal? OutputPerMillion);

/// <summary>
/// Back end → AI usage: who uses the AI and roughly what it costs, so an admin can see a heavy user
/// and limit them if they must. Counts and estimates only — never what was sent or answered.
/// </summary>
[ApiController]
[Route("api/admin/ai-usage")]
[Authorize(Roles = AppRoles.Admin)]
public class AiUsageController(AppDbContext db, TimeProvider time, LlmOptions llm) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Summary([FromQuery] int days = AiUsageWriter.KeepDays, CancellationToken ct = default)
    {
        if (!AiUsageReport.Periods.Contains(days))
        {
            return BadRequest(new { error = $"days must be one of {string.Join(", ", AiUsageReport.Periods)}." });
        }

        return Ok(await AiUsageReport.SummaryAsync(db, days, time.GetUtcNow(), (llm.EffectiveModel, llm.Provider.ToString()), ct));
    }

    /// <summary>One person's use; no <paramref name="userId"/> is the calls made with nobody signed in.</summary>
    [HttpGet("user")]
    public async Task<IActionResult> ForUser([FromQuery] int? userId, [FromQuery] int days = AiUsageWriter.KeepDays, CancellationToken ct = default)
    {
        if (!AiUsageReport.Periods.Contains(days))
        {
            return BadRequest(new { error = $"days must be one of {string.Join(", ", AiUsageReport.Periods)}." });
        }

        return Ok(await AiUsageReport.UserAsync(db, userId, days, time.GetUtcNow(), ct));
    }

    [HttpPut("price")]
    public async Task<IActionResult> Price(AiPriceRequest body, CancellationToken ct)
    {
        var model = body.Model?.Trim() ?? "";
        if (model.Length == 0 || model.Length > AiUsageReport.MaxModelLength)
        {
            return BadRequest(new { error = "Which model is this price for?" });
        }

        if ((body.InputPerMillion == null) != (body.OutputPerMillion == null))
        {
            return BadRequest(new { error = "Give both prices, or neither to go back to the default." });
        }

        if (body.InputPerMillion is < 0 or > 1000 || body.OutputPerMillion is < 0 or > 1000)
        {
            return BadRequest(new { error = "A price is dollars per million tokens, from 0 to 1,000." });
        }

        await AiUsageReport.SetPriceAsync(db, model, body.InputPerMillion, body.OutputPerMillion, ct);
        return NoContent();
    }
}
