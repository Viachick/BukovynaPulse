using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;

namespace BukovynaPulse;

public class MatchSyncWorker(
	IServiceScopeFactory scopeFactory,
	IConfiguration config,
	ILogger<MatchSyncWorker> logger) : BackgroundService
{
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		var nextDelay = await SyncAndNotifyAsync(stoppingToken);

		while (!stoppingToken.IsCancellationRequested)
		{
			await Task.Delay(nextDelay, stoppingToken);
			nextDelay = await SyncAndNotifyAsync(stoppingToken);
		}
	}

	public async Task<TimeSpan> SyncAndNotifyAsync(CancellationToken ct)
	{
		try
		{
			using var scope = scopeFactory.CreateScope();
			var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
			var scraper = scope.ServiceProvider.GetRequiredService<BukovynaScraperService>();
			var analyst = scope.ServiceProvider.GetRequiredService<BukovynaAnalystService>();

			var scrapedMatches = await scraper.ScrapeBukovynaMatchesAsync(ct);
			var subscribers = await db.Subscribers.Select(s => s.ChatId).ToListAsync(ct);
			var botToken = config["TelegramBotToken"];
			var bot = !string.IsNullOrWhiteSpace(botToken) ? new TelegramBotClient(botToken) : null;

			foreach (var item in scrapedMatches)
			{
				var existing = await db.Matches.FirstOrDefaultAsync(m => m.MatchKey == item.MatchKey, ct);
				if (existing is null)
				{
					db.Matches.Add(item);
				}
				else
				{
					int oldHome = existing.HomeScore ?? 0;
					int oldAway = existing.AwayScore ?? 0;
					int newHome = item.HomeScore ?? 0;
					int newAway = item.AwayScore ?? 0;

					if (item.HomeScore.HasValue && item.AwayScore.HasValue && (newHome != oldHome || newAway != oldAway))
					{
						if (bot is not null && subscribers.Count > 0)
						{
							var reaction = await analyst.GenerateInsightAsync(
								$"Зміна рахунку у матчі ФК Буковина ({item.Competition}): {item.HomeTeam} {newHome}:{newAway} {item.AwayTeam}. Напиши емоційну реакцію для чернівецьких вболівальників у 2 коротких реченнях.",
								"uk", ct);

							var goalMsg = $"🚨 **ГОООЛ! Зміна рахунку ({item.Competition})**\n" +
										  $"⚽ **{item.HomeTeam} {newHome} : {newAway} {item.AwayTeam}**\n\n" +
										  $"🎙 {EscapeMd(reaction)}";

							await BroadcastAsync(bot, subscribers, goalMsg, ct);
						}
					}

					existing.Status = item.Status;
					existing.UtcDate = item.UtcDate;
					existing.HomeScore = item.HomeScore;
					existing.AwayScore = item.AwayScore;
					if (!string.IsNullOrWhiteSpace(item.MatchUrl))
						existing.MatchUrl = item.MatchUrl;
				}
			}
			await db.SaveChangesAsync(ct);

			if (bot is not null && subscribers.Count > 0)
			{
				var now = DateTime.UtcNow;

				// 1. Прев'ю за 2 години до гри
				var upcoming = await db.Matches
					.Where(m => !m.PreMatchNotified && m.Status == "SCHEDULED" && m.UtcDate > now && m.UtcDate <= now.AddHours(2))
					.FirstOrDefaultAsync(ct);

				if (upcoming is not null)
				{
					var table = await scraper.GetUplStandingsSummaryAsync(false, "uk", ct);
					var insight = await analyst.GenerateInsightAsync(
						$"Незабаром матч УПЛ: {upcoming.HomeTeam} — {upcoming.AwayTeam} ({upcoming.UtcDate:dd.MM.yyyy}). Поточна таблиця:\n{table}\nЗроби стисле прев'ю у 4 пунктах.",
						"uk", ct);

					var msg = $"🟡⚫ **Сьогодні грає чернівецька «Буковина»!**\n🏆 {upcoming.Competition}\n⚽ **{upcoming.HomeTeam} — {upcoming.AwayTeam}**\n📅 {upcoming.UtcDate:dd.MM.yyyy}\n\n🧠 **ІІ-прев'ю:**\n{EscapeMd(insight)}";
					await BroadcastAsync(bot, subscribers, msg, ct);

					upcoming.PreMatchNotified = true;
					await db.SaveChangesAsync(ct);
				}

				// 2. Перевірка стартових складів за 45 хвилин до стартового свистка (як у MagpiesPulse)
				var lineupMatch = await db.Matches
					.Where(m => !m.LineupsNotified && m.Status == "SCHEDULED" && m.UtcDate > now && m.UtcDate <= now.AddMinutes(45))
					.FirstOrDefaultAsync(ct);

				if (lineupMatch is not null)
				{
					var squad = await scraper.GetSquadSummaryAsync("uk", ct);
					var lineupInsight = await analyst.GenerateInsightAsync(
						$"За 45 хвилин розпочнеться матч {lineupMatch.HomeTeam} — {lineupMatch.AwayTeam}. На основі актуальної заявки «Буковини»:\n{squad}\nСпрогнозуй ключових гравців основи та тактичний акцент у 3 коротких пунктах.",
						"uk", ct);

					var lineupMsg = $"📋 **45 хвилин до стартового свистка!**\n⚽ **{lineupMatch.HomeTeam} — {lineupMatch.AwayTeam}**\n\n🧠 **Передматчевий розклад:**\n{EscapeMd(lineupInsight)}";
					await BroadcastAsync(bot, subscribers, lineupMsg, ct);

					lineupMatch.LineupsNotified = true;
					await db.SaveChangesAsync(ct);
				}

				// 3. Підсумки після завершення матчу
				var finished = await db.Matches
					.Where(m => !m.PostMatchNotified && m.Status == "FINISHED" && m.UtcDate >= now.AddHours(-36))
					.FirstOrDefaultAsync(ct);

				if (finished is not null)
				{
					var details = await scraper.GetMatchDetailsSummaryAsync(finished.MatchUrl, "uk", ct);
					string detailsPrompt = string.IsNullOrWhiteSpace(details) ? "" : $"\nПротокол матчу:\n{details}";
					string detailsBlock = string.IsNullOrWhiteSpace(details) ? "" : $"\n\n{details}";

					var insight = await analyst.GenerateInsightAsync(
						$"Завершився матч УПЛ: {finished.HomeTeam} {finished.HomeScore}:{finished.AwayScore} {finished.AwayTeam}.{detailsPrompt}\nЗроби підсумковий аналіз результату у 4 пунктах.",
						"uk", ct);

					var msg = $"🏁 **Матч завершено!**\n🏆 {finished.Competition}\n⚽ **{finished.HomeTeam} {finished.HomeScore} : {finished.AwayScore} {finished.AwayTeam}**{detailsBlock}\n\n🧠 **ІІ-розбір:**\n{EscapeMd(insight)}";
					await BroadcastAsync(bot, subscribers, msg, ct);

					finished.PostMatchNotified = true;
					await db.SaveChangesAsync(ct);
				}
			}

			// Адаптивний інтервал як у MagpiesPulse: 1 хвилина під час гри, 15 хвилин у міжматчевий період
			bool hasLiveMatch = await db.Matches.AnyAsync(m =>
				m.Status == "IN_PLAY" || m.Status == "PAUSED" ||
				(m.UtcDate <= DateTime.UtcNow.AddMinutes(15) && m.UtcDate >= DateTime.UtcNow.AddHours(-2.5)), ct);

			return hasLiveMatch ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(15);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Помилка синхронізації матчів Буковини.");
			return TimeSpan.FromMinutes(5);
		}
	}

	private static async Task BroadcastAsync(ITelegramBotClient bot, List<long> chatIds, string text, CancellationToken ct)
	{
		foreach (var chatId in chatIds)
		{
			try { await bot.SendMessage(chatId, text, parseMode: ParseMode.Markdown, cancellationToken: ct); }
			catch { }
		}
	}

	public static string EscapeMd(string? text)
	{
		if (string.IsNullOrEmpty(text)) return string.Empty;
		return text.Replace('_', '-').Replace('*', ' ').Replace('`', '\'').Replace('[', '(').Replace(']', ')');
	}
}
