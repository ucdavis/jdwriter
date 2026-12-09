using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Server.Core.Data;
using Server.Core.Domain;

namespace Server.Core.Ai;

/// <summary>
/// Keeps each AI call's usage in the database (<see cref="AiUsage"/>) with the user who was signed
/// in when it was made: counts only, never content. Once a day it deletes usage older than
/// <see cref="KeepDays"/>.
///
/// A failure here is logged and swallowed: the model has already answered and its tokens are spent,
/// so the author's request must not fail because its usage could not be written down.
/// </summary>
public sealed class AiUsageWriter(IServiceScopeFactory scopes, IHttpContextAccessor http, ILogger<AiUsageWriter> logger)
    : IAiUsageSink
{
    /// <summary>30 days is enough for now (decided 2026-12-08); raise it to compare longer periods.</summary>
    public const int KeepDays = 30;

    private DateOnly _swept;

    public async Task SaveAsync(AiCall call)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // Not the request's token: the tokens are spent whether or not the author is still waiting.
            var signedIn = http.HttpContext?.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            int? userId = null;
            if (signedIn != null)
            {
                userId = await db.AppUsers.Where(u => u.NameIdentifier == signedIn)
                    .Select(u => (int?)u.Id)
                    .FirstOrDefaultAsync();
            }

            db.AiUsages.Add(new AiUsage
            {
                At = call.At,
                UserId = userId,
                Label = Trim(call.Label, 100),
                Provider = Trim(call.Provider, 40),
                Model = Trim(call.Model, 120),
                InputTokens = call.InputTokens ?? 0,
                OutputTokens = call.OutputTokens ?? 0,
                Ms = call.Ms,
            });
            await db.SaveChangesAsync();

            var today = DateOnly.FromDateTime(call.At.UtcDateTime);
            if (_swept != today)
            {
                _swept = today;
                await SweepAsync(db, call.At);
            }
        }
        catch (Exception ex)
        {
            // The exception, not the call: a database error names no prompt or JD text.
            logger.LogWarning(ex, "The usage of an AI call ({Label}) was not saved", call.Label);
        }
    }

    /// <summary>Delete usage older than <see cref="KeepDays"/> before <paramref name="now"/>.</summary>
    public static async Task<int> SweepAsync(AppDbContext db, DateTimeOffset now)
    {
        var cutoff = now.AddDays(-KeepDays);
        var old = await db.AiUsages.Where(u => u.At < cutoff).ToListAsync();
        db.AiUsages.RemoveRange(old);
        await db.SaveChangesAsync();
        return old.Count;
    }

    private static string Trim(string value, int max) => value.Length > max ? value[..max] : value;
}
