using System.Collections.Concurrent;

namespace Server.Core.Ai;

/// <summary>One AI call, as measured: what it was, how long it took, what it cost. Never its content.</summary>
public sealed record AiCall(
    DateTimeOffset At,
    string Label,
    long Ms,
    long? InputTokens,
    long? OutputTokens,
    long? ReasoningTokens,
    string Effort,
    string Provider,
    string Outcome,
    string Model = "");

/// <summary>Where a call's usage is kept for good (<see cref="AiUsageWriter"/>).</summary>
public interface IAiUsageSink
{
    Task SaveAsync(AiCall call);
}

/// <summary>
/// The last few AI calls, in memory, for the admin's Settings page: an admin can time a slow step
/// without reading server logs. Metadata only — no prompts, no answers — and gone on restart.
///
/// Every call that used tokens is also handed to the <see cref="IAiUsageSink"/>, which keeps it in
/// the database with who made it, for the AI usage page.
/// </summary>
public sealed class AiCallLog(IAiUsageSink? usage = null)
{
    public const int Capacity = 50;

    private readonly ConcurrentQueue<AiCall> _calls = new();

    /// <summary>Remember the call, and keep its usage if it used any tokens.</summary>
    public async Task RecordAsync(AiCall call)
    {
        Record(call);
        if (usage != null && (call.InputTokens > 0 || call.OutputTokens > 0))
        {
            await usage.SaveAsync(call);
        }
    }

    public void Record(AiCall call)
    {
        _calls.Enqueue(call);
        while (_calls.Count > Capacity && _calls.TryDequeue(out _))
        {
        }
    }

    /// <summary>Newest first.</summary>
    public List<AiCall> Recent() => [.. _calls.Reverse()];
}
