namespace Server.Core.Domain;

/// <summary>
/// One AI call, kept so an admin can see who uses the AI and roughly what it costs (decided
/// 2026-12-08), and limit someone if they must. Counts only: which step, which model, how many
/// tokens, how long — never the prompt, the answer, or any JD text. Kept 30 days
/// (<see cref="Ai.AiUsageWriter.KeepDays"/>), then deleted.
/// </summary>
public class AiUsage
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }

    /// <summary>Who was signed in when the call was made. Null for a call outside a signed-in request.</summary>
    public int? UserId { get; set; }
    public AppUser? User { get; set; }

    /// <summary>The step that made the call ("envelope-check", "intake-rank", …).</summary>
    public string Label { get; set; } = "";
    public string Provider { get; set; } = "";

    /// <summary>The model or Azure deployment name; prices are set per model.</summary>
    public string Model { get; set; } = "";

    public long InputTokens { get; set; }

    /// <summary>Output tokens, reasoning included (both providers bill reasoning as output).</summary>
    public long OutputTokens { get; set; }

    public long Ms { get; set; }
}
