using Microsoft.EntityFrameworkCore;
using BukovynaPulse;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<AppDbContext>(options =>
	options.UseNpgsql(connectionString));

builder.Services.AddMemoryCache();

builder.Services.AddHttpClient<BukovynaScraperService>()
	.AddStandardResilienceHandler();

builder.Services.AddHttpClient<BukovynaAnalystService>()
	.AddStandardResilienceHandler();

builder.Services.AddHostedService<MatchSyncWorker>();
builder.Services.AddHostedService<BukovynaBotWorker>();

builder.Services.AddOpenApi();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
	var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
	await db.Database.EnsureCreatedAsync();

	await db.Database.ExecuteSqlRawAsync(
		"ALTER TABLE \"Matches\" ADD COLUMN IF NOT EXISTS \"MatchUrl\" text NULL;");
	await db.Database.ExecuteSqlRawAsync(
		"ALTER TABLE \"Matches\" ADD COLUMN IF NOT EXISTS \"LineupsNotified\" boolean NOT NULL DEFAULT FALSE;");
}

if (app.Environment.IsDevelopment())
{
	app.MapOpenApi();
}

app.MapMethods("/", ["GET", "HEAD"], () => "BukovynaPulse API (FC Bukovyna Chernivtsi Tracker & AI Analyst) is running!");
app.MapGet("/api/matches", async (AppDbContext db) =>
	await db.Matches.OrderByDescending(m => m.UtcDate).Take(10).ToListAsync());

var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
app.Run($"http://0.0.0:{port}");
