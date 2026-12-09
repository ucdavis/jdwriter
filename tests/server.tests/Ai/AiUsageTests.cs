using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Server.Core.Ai;
using Server.Core.Data;
using Server.Core.Domain;

namespace Server.Tests.Ai;

/// <summary>AI usage per user: kept with who made the call, never what was in it, priced per model.</summary>
public class AiUsageTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 20, 0, 0, TimeSpan.Zero);

    private static AiCall Call(string label, long input, long output, string model = "gpt-6-luna", DateTimeOffset? at = null) =>
        new(at ?? Now, label, 1500, input, output, null, "medium", "AzureOpenAi", "ok", model);

    /// <summary>A writer over one in-memory database, with <paramref name="signedIn"/> as the request's user.</summary>
    private static (AiUsageWriter Writer, IServiceProvider Services) Writer(string? signedIn)
    {
        var name = $"Usage_{Guid.NewGuid():N}";
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name))
            .BuildServiceProvider();

        var context = new DefaultHttpContext();
        if (signedIn != null)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, signedIn)], "test"));
        }

        var writer = new AiUsageWriter(
            services.GetRequiredService<IServiceScopeFactory>(),
            new HttpContextAccessor { HttpContext = context },
            NullLogger<AiUsageWriter>.Instance);
        return (writer, services);
    }

    [Fact]
    public async Task A_call_is_kept_with_the_signed_in_user_and_its_counts()
    {
        var (writer, services) = Writer("oid-1");
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AppUsers.Add(new AppUser { Id = 7, NameIdentifier = "oid-1", DisplayName = "Pat Author" });
            await db.SaveChangesAsync();
        }

        await new AiCallLog(writer).RecordAsync(Call("envelope-check", 1200, 900));

        using var read = services.CreateScope();
        var kept = await read.ServiceProvider.GetRequiredService<AppDbContext>().AiUsages.SingleAsync();
        kept.Should().BeEquivalentTo(new
        {
            UserId = 7, Label = "envelope-check", Provider = "AzureOpenAi", Model = "gpt-6-luna",
            InputTokens = 1200L, OutputTokens = 900L, Ms = 1500L,
        });
    }

    [Fact]
    public async Task A_call_without_a_signed_in_user_is_kept_with_none_and_a_failed_call_is_not_kept()
    {
        var (writer, services) = Writer(null);
        var log = new AiCallLog(writer);

        await log.RecordAsync(Call("classify.rank", 10, 5));
        await log.RecordAsync(new AiCall(Now, "classify.distill", 30, null, null, null, "low", "AzureOpenAi", "failed: HTTP 500"));

        using var read = services.CreateScope();
        var kept = await read.ServiceProvider.GetRequiredService<AppDbContext>().AiUsages.ToListAsync();
        kept.Should().ContainSingle().Which.UserId.Should().BeNull();
        log.Recent().Should().HaveCount(2, "the admin's recent-call list still shows the failure");
    }

    [Fact]
    public async Task Usage_older_than_30_days_is_deleted()
    {
        using var db = TestDbContextFactory.CreateInMemory();
        db.AiUsages.AddRange(
            new AiUsage { At = Now.AddDays(-31), Label = "old" },
            new AiUsage { At = Now.AddDays(-29), Label = "recent" });
        await db.SaveChangesAsync();

        (await AiUsageWriter.SweepAsync(db, Now)).Should().Be(1);
        (await db.AiUsages.Select(u => u.Label).ToListAsync()).Should().Equal("recent");
    }

    [Fact]
    public void Nothing_but_counts_and_names_of_steps_is_kept()
    {
        // A guard: a text column added here could carry a prompt or JD text into the database.
        typeof(AiUsage).GetProperties().Where(p => p.PropertyType == typeof(string)).Select(p => p.Name)
            .Should().BeEquivalentTo("Label", "Provider", "Model");
    }

    private static async Task<AppDbContext> Seeded()
    {
        var db = TestDbContextFactory.CreateInMemory();
        db.AppUsers.AddRange(
            new AppUser { Id = 1, NameIdentifier = "a", DisplayName = "Light User", Email = "light@example.edu" },
            new AppUser { Id = 2, NameIdentifier = "b", LoginId = "heavy" });
        db.AiUsages.AddRange(
            new AiUsage { At = Now.AddHours(-1), UserId = 1, Label = "envelope-check", Model = "gpt-6-luna", Provider = "AzureOpenAi", InputTokens = 1_000_000, OutputTokens = 0 },
            new AiUsage { At = Now.AddDays(-2), UserId = 2, Label = "intake-rank", Model = "gpt-6-luna", Provider = "AzureOpenAi", InputTokens = 2_000_000, OutputTokens = 1_000_000 },
            new AiUsage { At = Now.AddDays(-3), UserId = 2, Label = "envelope-check", Model = "gpt-6-luna", Provider = "AzureOpenAi", InputTokens = 500_000, OutputTokens = 500_000 },
            new AiUsage { At = Now.AddDays(-2), UserId = null, Label = "intake-rank", Model = "gpt-6-luna", Provider = "AzureOpenAi", InputTokens = 100_000, OutputTokens = 0 },
            new AiUsage { At = Now.AddDays(-20), UserId = 1, Label = "envelope-check", Model = "gpt-6-luna", Provider = "AzureOpenAi", InputTokens = 1_000_000, OutputTokens = 0 });
        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task Each_person_s_use_is_totalled_at_2_dollars_per_million_until_a_price_is_set()
    {
        using var db = await Seeded();

        var week = await AiUsageReport.SummaryAsync(db, 7, Now);

        week.Users.Select(u => (u.Name, u.Calls, u.Cost)).Should().Equal(
            ("heavy", 2L, 8m),
            ("Light User", 1L, 2m),
            (AiUsageReport.NoUser, 1L, 0.2m));
        week.Users[1].Email.Should().Be("light@example.edu");
        week.Totals.Should().Be(new AiUsageTotals(4, 3_600_000, 1_500_000, 10.2m));
        week.Models.Should().ContainSingle().Which.Price.Should().Be(new AiPrice(2m, 2m, true));

        (await AiUsageReport.SummaryAsync(db, 30, Now)).Totals.Calls.Should().Be(5);
        (await AiUsageReport.SummaryAsync(db, 7, Now, ("gpt-7", "AzureOpenAi"))).Models.Select(m => (m.Model, m.Calls))
            .Should().Equal(("gpt-7", 0L), ("gpt-6-luna", 4L));
        (await AiUsageReport.SummaryAsync(db, 1, Now)).Users.Select(u => u.Name).Should().Equal("Light User");
    }

    [Fact]
    public async Task A_price_an_admin_sets_reprices_every_past_call_and_clearing_it_goes_back_to_the_default()
    {
        using var db = await Seeded();

        await AiUsageReport.SetPriceAsync(db, "gpt-6-luna", 1.25m, 10m);
        var priced = await AiUsageReport.SummaryAsync(db, 7, Now);
        priced.Models.Single().Price.Should().Be(new AiPrice(1.25m, 10m, false));
        // heavy: 2.5M in × 1.25 + 1.5M out × 10 = 3.125 + 15
        priced.Users[0].Should().BeEquivalentTo(new { Name = "heavy", Cost = 18.125m });

        await AiUsageReport.SetPriceAsync(db, "gpt-6-luna", null, null);
        (await AiUsageReport.SummaryAsync(db, 7, Now)).Models.Single().Price.IsDefault.Should().BeTrue();
        (await db.AppSettings.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task One_person_s_use_is_shown_by_campus_day_and_by_step()
    {
        using var db = await Seeded();

        var heavy = await AiUsageReport.UserAsync(db, 2, 30, Now);

        heavy.Name.Should().Be("heavy");
        heavy.PerDay.Select(d => (d.Day, d.Calls)).Should().Equal(("2026-12-05", 1L), ("2026-12-06", 1L));
        heavy.PerStep.Select(s => (s.Label, s.Cost)).Should().Equal(("intake-rank", 6m), ("envelope-check", 2m));
        heavy.Totals.Cost.Should().Be(8m);

        (await AiUsageReport.UserAsync(db, null, 30, Now)).Name.Should().Be(AiUsageReport.NoUser);
    }
}
