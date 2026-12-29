using Microsoft.EntityFrameworkCore;

namespace BukovynaPulse;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
	public DbSet<BukovynaMatch> Matches => Set<BukovynaMatch>();
	public DbSet<Subscriber> Subscribers => Set<Subscriber>();
}

public class BukovynaMatch
{
	public int Id { get; set; }
	public string MatchKey { get; set; } = string.Empty;
	public string Competition { get; set; } = "Українська Прем'єр-ліга";
	public string HomeTeam { get; set; } = string.Empty;
	public string AwayTeam { get; set; } = string.Empty;
	public DateTime UtcDate { get; set; }
	public string Status { get; set; } = "SCHEDULED";
	public int? HomeScore { get; set; }
	public int? AwayScore { get; set; }
	public string? MatchUrl { get; set; }
	public bool PreMatchNotified { get; set; }
	public bool LineupsNotified { get; set; }
	public bool PostMatchNotified { get; set; }
}

public class Subscriber
{
	public int Id { get; set; }
	public long ChatId { get; set; }
	public string? Username { get; set; }
	public DateTime SubscribedAt { get; set; } = DateTime.UtcNow;
}
