using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace BukovynaPulse.Tests;

public class BukovynaPulseTests
{
    private static AppDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task Database_CanAddAndQueryMatchesAndSubscribers()
    {
        await using var db = CreateInMemoryDb();

        db.Subscribers.Add(new Subscriber { ChatId = 123456789, Username = "chernivtsi_fan" });
        db.Matches.Add(new BukovynaMatch
        {
            MatchKey = "2027-02-27_Оболонь_Буковина",
            HomeTeam = "Оболонь",
            AwayTeam = "Буковина",
            Status = "SCHEDULED",
            UtcDate = new DateTime(2027, 2, 27, 13, 0, 0, DateTimeKind.Utc)
        });
        await db.SaveChangesAsync();

        Assert.Equal(1, await db.Subscribers.CountAsync());
        var match = await db.Matches.FirstOrDefaultAsync(m => m.AwayTeam == "Буковина");
        Assert.NotNull(match);
        Assert.Equal("SCHEDULED", match.Status);
    }

    [Fact]
    public void EscapeMd_RemovesUnsafeTelegramMarkdownSymbols()
    {
        string dirty = "Гол *Бойчука* [87'] _супер_ `удар`";
        string clean = MatchSyncWorker.EscapeMd(dirty);

        Assert.DoesNotContain("*", clean);
        Assert.DoesNotContain("[", clean);
        Assert.DoesNotContain("_", clean);
        Assert.DoesNotContain("`", clean);
    }

	[Fact]
	public async Task Scraper_ReturnsFormattedStandings_WithBukovyna()
	{
		var httpClient = new HttpClient();
		var cache = new MemoryCache(new MemoryCacheOptions());
		var scraper = new BukovynaScraperService(httpClient, cache, NullLogger<BukovynaScraperService>.Instance);

		var result = await scraper.GetUplStandingsSummaryAsync(false, "uk");
		Assert.Contains("🏆", result);
		Assert.Contains("Буковина", result);
	}

}
