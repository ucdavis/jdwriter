using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Server.Core.Data;
using Server.Core.Domain;

namespace Server.Core.Ai;

/// <summary>A model's price in dollars per million tokens. <c>IsDefault</c>: no admin has set one.</summary>
public sealed record AiPrice(decimal InputPerMillion, decimal OutputPerMillion, bool IsDefault)
{
    public decimal Cost(long inputTokens, long outputTokens) =>
        (inputTokens * InputPerMillion + outputTokens * OutputPerMillion) / 1_000_000m;
}

public sealed record AiUsageTotals(long Calls, long InputTokens, long OutputTokens, decimal Cost);

public sealed record AiUsageUserRow(
    int? UserId, string Name, string? Email, long Calls, long InputTokens, long OutputTokens, decimal Cost, DateTimeOffset LastAt);

public sealed record AiUsageModelRow(
    string Model, string Provider, long Calls, long InputTokens, long OutputTokens, decimal Cost, AiPrice Price);

public sealed record AiUsageSummary(int Days, AiUsageTotals Totals, List<AiUsageUserRow> Users, List<AiUsageModelRow> Models);

public sealed record AiUsageDay(string Day, long Calls, long InputTokens, long OutputTokens, decimal Cost);

public sealed record AiUsageStep(string Label, long Calls, long InputTokens, long OutputTokens, decimal Cost);

public sealed record AiUsageUserDetail(int? UserId, string Name, int Days, AiUsageTotals Totals, List<AiUsageDay> PerDay, List<AiUsageStep> PerStep);

/// <summary>
/// Who uses the AI and what it costs, for the admin's AI usage page (decided 2026-12-08).
///
/// Cost is an estimate: tokens times a price per million an admin sets for each model, $2 in and
/// out until they do (<see cref="DefaultPerMillion"/>). It is worked out when the page is read, not
/// when the call is made, so correcting a price corrects every past estimate too. It ignores
/// discounts such as cached input, so it errs high.
/// </summary>
public static class AiUsageReport
{
    public const decimal DefaultPerMillion = 2m;

    /// <summary>The periods the page offers, in days.</summary>
    /// <remarks>The longest is all that is kept (<see cref="AiUsageWriter.KeepDays"/>).</remarks>
    public static readonly int[] Periods = [1, 7, AiUsageWriter.KeepDays];

    private const string PricePrefix = "ai-price:";

    /// <summary>A label for calls made with nobody signed in.</summary>
    public const string NoUser = "No signed-in user";

    /// <param name="current">The model configured now, listed even before it is used so its price can be set first.</param>
    public static async Task<AiUsageSummary> SummaryAsync(
        AppDbContext db, int days, DateTimeOffset now, (string Model, string Provider)? current = null, CancellationToken ct = default)
    {
        var since = now.AddDays(-days);
        var groups = await db.AiUsages
            .Where(u => u.At >= since)
            .GroupBy(u => new { u.UserId, u.Model, u.Provider })
            .Select(g => new
            {
                g.Key.UserId,
                g.Key.Model,
                g.Key.Provider,
                Calls = g.LongCount(),
                In = g.Sum(u => u.InputTokens),
                Out = g.Sum(u => u.OutputTokens),
                LastAt = g.Max(u => u.At),
            })
            .ToListAsync(ct);

        var prices = await PricesAsync(db, ct);
        var ids = groups.Where(g => g.UserId != null).Select(g => g.UserId!.Value).Distinct().ToList();
        var people = await db.AppUsers.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        var users = groups
            .GroupBy(g => g.UserId)
            .Select(byUser =>
            {
                AppUser? person = null;
                if (byUser.Key != null)
                {
                    people.TryGetValue(byUser.Key.Value, out person);
                }

                return new AiUsageUserRow(
                    byUser.Key,
                    NameOf(byUser.Key, person),
                    person?.Email,
                    byUser.Sum(g => g.Calls),
                    byUser.Sum(g => g.In),
                    byUser.Sum(g => g.Out),
                    Round(byUser.Sum(g => PriceOf(prices, g.Model).Cost(g.In, g.Out))),
                    byUser.Max(g => g.LastAt));
            })
            .OrderByDescending(u => u.Cost)
            .ThenByDescending(u => u.Calls)
            .ToList();

        var models = groups
            .GroupBy(g => (g.Model, g.Provider))
            .Select(byModel =>
            {
                var price = PriceOf(prices, byModel.Key.Model);
                var input = byModel.Sum(g => g.In);
                var output = byModel.Sum(g => g.Out);
                return new AiUsageModelRow(
                    byModel.Key.Model, byModel.Key.Provider, byModel.Sum(g => g.Calls), input, output,
                    Round(price.Cost(input, output)), price);
            })
            .OrderByDescending(m => m.Calls)
            .ToList();

        var inUse = current ?? ("", "");
        if (inUse.Model.Length > 0 && !models.Any(m => m.Model == inUse.Model))
        {
            models.Insert(0, new AiUsageModelRow(inUse.Model, inUse.Provider, 0, 0, 0, 0m, PriceOf(prices, inUse.Model)));
        }

        var totals = new AiUsageTotals(
            users.Sum(u => u.Calls), users.Sum(u => u.InputTokens), users.Sum(u => u.OutputTokens),
            Round(groups.Sum(g => PriceOf(prices, g.Model).Cost(g.In, g.Out))));

        return new AiUsageSummary(days, totals, users, models);
    }

    /// <summary>One person's use, by day (campus time) and by step, most costly step first.</summary>
    public static async Task<AiUsageUserDetail> UserAsync(
        AppDbContext db, int? userId, int days, DateTimeOffset now, CancellationToken ct = default)
    {
        var since = now.AddDays(-days);
        var rows = await db.AiUsages
            .Where(u => u.At >= since && u.UserId == userId)
            .Select(u => new { u.At, u.Label, u.Model, u.InputTokens, u.OutputTokens })
            .ToListAsync(ct);

        var prices = await PricesAsync(db, ct);
        var person = userId == null ? null : await db.AppUsers.FirstOrDefaultAsync(u => u.Id == userId, ct);
        var zone = Campus();

        var perDay = rows
            .GroupBy(r => TimeZoneInfo.ConvertTime(r.At, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Select(g => new AiUsageDay(g.Key, g.LongCount(), g.Sum(r => r.InputTokens), g.Sum(r => r.OutputTokens),
                Round(g.Sum(r => PriceOf(prices, r.Model).Cost(r.InputTokens, r.OutputTokens)))))
            .OrderBy(d => d.Day, StringComparer.Ordinal)
            .ToList();

        var perStep = rows
            .GroupBy(r => r.Label)
            .Select(g => new AiUsageStep(g.Key, g.LongCount(), g.Sum(r => r.InputTokens), g.Sum(r => r.OutputTokens),
                Round(g.Sum(r => PriceOf(prices, r.Model).Cost(r.InputTokens, r.OutputTokens)))))
            .OrderByDescending(s => s.Cost)
            .ThenByDescending(s => s.Calls)
            .ToList();

        var totals = new AiUsageTotals(rows.Count, rows.Sum(r => r.InputTokens), rows.Sum(r => r.OutputTokens),
            Round(rows.Sum(r => PriceOf(prices, r.Model).Cost(r.InputTokens, r.OutputTokens))));

        return new AiUsageUserDetail(userId, NameOf(userId, person), days, totals, perDay, perStep);
    }

    /// <summary>Every price an admin has set, by model.</summary>
    public static async Task<Dictionary<string, AiPrice>> PricesAsync(AppDbContext db, CancellationToken ct = default)
    {
        var rows = await db.AppSettings.Where(s => s.Name.StartsWith(PricePrefix)).ToListAsync(ct);
        var prices = new Dictionary<string, AiPrice>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var parts = row.Value.Split('|');
            if (parts.Length == 2
                && decimal.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var input)
                && decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var output))
            {
                prices[row.Name[PricePrefix.Length..]] = new AiPrice(input, output, false);
            }
        }

        return prices;
    }

    /// <summary>Set a model's price, or with nulls go back to the default.</summary>
    public static async Task SetPriceAsync(
        AppDbContext db, string model, decimal? inputPerMillion, decimal? outputPerMillion, CancellationToken ct = default)
    {
        var name = PricePrefix + model;
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Name == name, ct);
        if (inputPerMillion == null || outputPerMillion == null)
        {
            if (row != null)
            {
                db.AppSettings.Remove(row);
            }
        }
        else
        {
            var value = string.Create(CultureInfo.InvariantCulture, $"{inputPerMillion.Value}|{outputPerMillion.Value}");
            if (row == null)
            {
                db.AppSettings.Add(new AppSetting { Name = name, Value = value });
            }
            else
            {
                row.Value = value;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>The longest model name a price can be kept for (the setting's name holds the model).</summary>
    public static int MaxModelLength => 100 - PricePrefix.Length;

    private static AiPrice PriceOf(Dictionary<string, AiPrice> prices, string model) =>
        prices.TryGetValue(model, out var price) ? price : new AiPrice(DefaultPerMillion, DefaultPerMillion, true);

    private static string NameOf(int? userId, AppUser? person)
    {
        if (userId == null)
        {
            return NoUser;
        }

        if (person == null)
        {
            return $"User {userId}";
        }

        return person.DisplayName ?? person.LoginId ?? person.Email ?? $"User {userId}";
    }

    /// <summary>To a hundredth of a cent, so a few small calls don't round to nothing.</summary>
    private static decimal Round(decimal dollars) => Math.Round(dollars, 4);

    /// <summary>Days end at midnight on campus, not in UTC.</summary>
    private static TimeZoneInfo Campus() =>
        TimeZoneInfo.TryFindSystemTimeZoneById("America/Los_Angeles", out var zone) ? zone : TimeZoneInfo.Utc;
}
