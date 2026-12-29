using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace BukovynaPulse;

public class BukovynaBotWorker(IConfiguration config, IServiceScopeFactory scopeFactory) : BackgroundService
{
	private static readonly ConcurrentDictionary<long, string> UserLanguages = new();

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		var token = config["TelegramBotToken"];
		if (string.IsNullOrWhiteSpace(token)) return;

		var botClient = new TelegramBotClient(token);

		await botClient.SetMyCommands(
[
	new BotCommand { Command = "start", Description = "🟡⚫ Головне меню та підписка" },
			new BotCommand { Command = "live", Description = "🔴 Матч наживо (Live)" },
			new BotCommand { Command = "next", Description = "📅 Наступний матч УПЛ" },
			new BotCommand { Command = "last", Description = "🏁 Минулий матч, голи та склади" },
			new BotCommand { Command = "schedule", Description = "🗓 Календар матчів Буковини" },
			new BotCommand { Command = "squad", Description = "👥 Склад команди" },
			new BotCommand { Command = "table", Description = "🏆 Турнірна таблиця УПЛ (Топ-5)" },
			new BotCommand { Command = "fulltable", Description = "📋 Повна таблиця УПЛ" },
			new BotCommand { Command = "lang", Description = "🇬🇧 Змінити мову (UK / EN)" }
], cancellationToken: stoppingToken);

		await botClient.SetMyCommands(
		[
			new BotCommand { Command = "start", Description = "🟡⚫ Main menu & subscribe" },
			new BotCommand { Command = "live", Description = "🔴 Live match status" },
			new BotCommand { Command = "next", Description = "📅 Next UPL match" },
			new BotCommand { Command = "last", Description = "🏁 Last match, goals & lineups" },
			new BotCommand { Command = "schedule", Description = "🗓 Bukovyna fixtures schedule" },
			new BotCommand { Command = "squad", Description = "👥 Team squad" },
			new BotCommand { Command = "table", Description = "🏆 UPL Standings (Top 5)" },
			new BotCommand { Command = "fulltable", Description = "📋 Full UPL Table" },
			new BotCommand { Command = "lang", Description = "🇺🇦 Switch language (EN / UK)" }
		], languageCode: "en", cancellationToken: stoppingToken);


		botClient.StartReceiving(
			updateHandler: HandleUpdateAsync,
			errorHandler: (_, ex, _) => { Console.WriteLine($"Telegram error: {ex.Message}"); return Task.CompletedTask; },
			receiverOptions: new ReceiverOptions { AllowedUpdates = [UpdateType.Message, UpdateType.CallbackQuery] },
			cancellationToken: stoppingToken
		);

		await Task.Delay(Timeout.Infinite, stoppingToken);
	}

	private async Task HandleUpdateAsync(ITelegramBotClient bot, Update update, CancellationToken ct)
	{
		if (update.CallbackQuery is { Data: { } data, Message: { } cbMessage } callback)
		{
			await bot.AnswerCallbackQuery(callback.Id, cancellationToken: ct);
			await ProcessInputAsync(bot, cbMessage.Chat.Id, callback.From.Username, callback.From.LanguageCode, data, ct);
			return;
		}

		if (update.Message is { Text: { } text } message)
		{
			await ProcessInputAsync(bot, message.Chat.Id, message.Chat.Username, message.From?.LanguageCode, text, ct);
		}
	}

	private async Task ProcessInputAsync(
		ITelegramBotClient bot,
		long chatId,
		string? username,
		string? languageCode,
		string text,
		CancellationToken ct)
	{
		string lang = UserLanguages.GetOrAdd(chatId, _ =>
		{
			var code = languageCode?.ToLowerInvariant() ?? "uk";
			return code.StartsWith("en") ? "en" : "uk";
		});

		await bot.SendChatAction(chatId, ChatAction.Typing, cancellationToken: ct);

		using var scope = scopeFactory.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
		var scraper = scope.ServiceProvider.GetRequiredService<BukovynaScraperService>();
		var analyst = scope.ServiceProvider.GetRequiredService<BukovynaAnalystService>();

		var command = text.Split(' ')[0].ToLowerInvariant();
		var keyboard = BuildKeyboard(lang);

		switch (command)
		{
			case "/start":
				if (!await db.Subscribers.AnyAsync(s => s.ChatId == chatId, ct))
				{
					db.Subscribers.Add(new Subscriber { ChatId = chatId, Username = username });
					await db.SaveChangesAsync(ct);
				}

				string welcome = lang == "en"
					? "🟡⚫ **Yellow-Blacks Forward!** Welcome to **BukovynaPulse** — your live hub for **FC Bukovyna Chernivtsi** in the Ukrainian Premier League.\n\nUse the interactive menu below or ask any question about the club, players, or fixtures!"
					: "🟡⚫ **Жовто-чорні вперед!** Вітаємо у **BukovynaPulse** — головному пульсі **ФК «Буковина» (Чернівці)** в УПЛ.\n\nКористуйтеся інтерактивним меню нижче або ставте будь-яке запитання про клуб, гравців чи матчі!";

				await bot.SendMessage(chatId, welcome, parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;

			case "/lang":
				lang = lang == "uk" ? "en" : "uk";
				UserLanguages[chatId] = lang;
				keyboard = BuildKeyboard(lang);

				string langMsg = lang == "en"
					? "🇬🇧 Language switched to **English**!"
					: "🇺🇦 Мову змінено на **Українську**!";

				await bot.SendMessage(chatId, langMsg, parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;

			case "/live":
				var liveMatch = await db.Matches
					.Where(m => m.Status == "IN_PLAY" || m.Status == "PAUSED" ||
								(m.UtcDate <= DateTime.UtcNow && m.UtcDate >= DateTime.UtcNow.AddHours(-2.5) && m.Status != "FINISHED"))
					.FirstOrDefaultAsync(ct);

				if (liveMatch is null)
				{
					string noLive = lang == "en"
						? "⏸ **No live match right now.**\nCheck **📅 Next Match** for the upcoming UPL fixture!"
						: "⏸ **Зараз «Буковина» не грає.**\nНатисніть **📅 Наступний матч**, щоб дізнатися дату наступної гри УПЛ!";
					await bot.SendMessage(chatId, noLive, parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				}
				else
				{
					string liveCard = $"🔴 **LIVE ({liveMatch.Competition})**\n⚽ **{liveMatch.HomeTeam} {liveMatch.HomeScore ?? 0} : {liveMatch.AwayScore ?? 0} {liveMatch.AwayTeam}**";
					if (lang == "en")
						liveCard = await analyst.TranslateMatchProtocolToEnglishAsync(liveCard, ct);
					await bot.SendMessage(chatId, liveCard, parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				}
				break;

			case "/next":
				var nextMatch = await db.Matches
					.Where(m => m.Status == "SCHEDULED" && m.UtcDate >= DateTime.UtcNow.Date)
					.OrderBy(m => m.UtcDate)
					.FirstOrDefaultAsync(ct);

				if (nextMatch is null)
				{
					await bot.SendMessage(chatId,
						lang == "en" ? "No upcoming UPL fixtures found yet." : "Найближчих матчів у календарі УПЛ поки немає.",
						replyMarkup: keyboard, cancellationToken: ct);
					break;
				}

				var standings = await scraper.GetUplStandingsSummaryAsync(false, lang, ct);
				string nextHeaderBlock = $"🏆 {nextMatch.Competition}\n⚽ **{nextMatch.HomeTeam} — {nextMatch.AwayTeam}**\n📆 {nextMatch.UtcDate:dd.MM.yyyy}";
				if (lang == "en")
					nextHeaderBlock = await analyst.TranslateMatchProtocolToEnglishAsync(nextHeaderBlock, ct);

				string nextPrompt = lang == "en"
					? $"Upcoming UPL match: {nextMatch.HomeTeam} vs {nextMatch.AwayTeam} ({nextMatch.UtcDate:dd.MM.yyyy}). Standings:\n{standings}\nGive a concise preview in 4 bullet points."
					: $"Наступний матч УПЛ: {nextMatch.HomeTeam} — {nextMatch.AwayTeam} ({nextMatch.UtcDate:dd.MM.yyyy}). Таблиця:\n{standings}\nЗроби стисле прев'ю у 4 пунктах.";

				var preview = await analyst.GenerateInsightAsync(nextPrompt, lang, ct);
				string nextTitle = lang == "en" ? "📅 **Next Match:**" : "📅 **Наступний матч:**";
				string aiLabel = lang == "en" ? "🧠 **AI Preview:**" : "🧠 **ІІ-прев'ю:**";

				await bot.SendMessage(chatId,
					$"{nextTitle}\n{nextHeaderBlock}\n\n{aiLabel}\n{MatchSyncWorker.EscapeMd(preview)}",
					parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;

			case "/last":
				var lastMatch = await db.Matches
					.Where(m => m.Status == "FINISHED")
					.OrderByDescending(m => m.UtcDate)
					.FirstOrDefaultAsync(ct);

				if (lastMatch is null)
				{
					await bot.SendMessage(chatId,
						lang == "en" ? "No finished matches in the database yet." : "Зіграних матчів у базі поки немає.",
						replyMarkup: keyboard, cancellationToken: ct);
					break;
				}

				var details = await scraper.GetMatchDetailsSummaryAsync(lastMatch.MatchUrl, lang, ct);
				string rawCard = $"🏆 {lastMatch.Competition}\n⚽ **{lastMatch.HomeTeam} {lastMatch.HomeScore} : {lastMatch.AwayScore} {lastMatch.AwayTeam}**\n📆 {lastMatch.UtcDate:dd.MM.yyyy}" +
								 (string.IsNullOrWhiteSpace(details) ? "" : $"\n\n{details}");

				if (lang == "en")
					rawCard = await analyst.TranslateMatchProtocolToEnglishAsync(rawCard, ct);

				string detailsPrompt = string.IsNullOrWhiteSpace(details) ? "" : $"\nMatch protocol:\n{details}";
				string lastPrompt = lang == "en"
					? $"Last UPL match: {lastMatch.HomeTeam} {lastMatch.HomeScore}:{lastMatch.AwayScore} {lastMatch.AwayTeam} ({lastMatch.UtcDate:dd.MM.yyyy}).{detailsPrompt}\nGive a concise post-match review in 4 bullet points."
					: $"Останній матч УПЛ: {lastMatch.HomeTeam} {lastMatch.HomeScore}:{lastMatch.AwayScore} {lastMatch.AwayTeam} ({lastMatch.UtcDate:dd.MM.yyyy}).{detailsPrompt}\nЗроби стислий аналіз результату у 4 пунктах.";

				var review = await analyst.GenerateInsightAsync(lastPrompt, lang, ct);
				string lastHeader = lang == "en" ? "🏁 **Last Match:**" : "🏁 **Минулий матч:**";
				string reviewLabel = lang == "en" ? "🧠 **AI Review:**" : "🧠 **ІІ-розбір:**";

				await bot.SendMessage(chatId,
					$"{lastHeader}\n{rawCard}\n\n{reviewLabel}\n{MatchSyncWorker.EscapeMd(review)}",
					parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;

			case "/schedule":
				var schedule = await scraper.GetScheduleSummaryAsync(lang, ct);
				if (lang == "en")
					schedule = await analyst.TranslateMatchProtocolToEnglishAsync(schedule, ct);
				await bot.SendMessage(chatId, schedule, parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;

			case "/squad":
				var squad = await scraper.GetSquadSummaryAsync(lang, ct);
				if (lang == "en")
					squad = await analyst.TranslateMatchProtocolToEnglishAsync(squad, ct);
				await bot.SendMessage(chatId, squad, parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;

			case "/table":
				var shortTable = await scraper.GetUplStandingsSummaryAsync(false, lang, ct);
				if (lang == "en")
					shortTable = await analyst.TranslateMatchProtocolToEnglishAsync(shortTable, ct);
				await bot.SendMessage(chatId, shortTable, parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;

			case "/fulltable":
				var fullTable = await scraper.GetUplStandingsSummaryAsync(true, lang, ct);
				if (lang == "en")
					fullTable = await analyst.TranslateMatchProtocolToEnglishAsync(fullTable, ct);
				await bot.SendMessage(chatId, fullTable, parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;

			case "/stats":
				if (!long.TryParse(config["AdminChatId"], out var adminId) || chatId != adminId)
				{
					await bot.SendMessage(chatId, "⛔ Доступ заборонено.", cancellationToken: ct);
					break;
				}

				var totalSubs = await db.Subscribers.CountAsync(ct);
				var totalMatches = await db.Matches.CountAsync(ct);
				await bot.SendMessage(chatId,
$"📊 Статистика BukovynaPulse:\n👥 Підписників: {totalSubs}\n⚽ Матчів у БД: {totalMatches}",
parseMode: ParseMode.Markdown, replyMarkup: keyboard, cancellationToken: ct);
				break;
			default:
				var currentStandings = await scraper.GetUplStandingsSummaryAsync(true, lang, ct);
				var recentMatches = await db.Matches
				.OrderByDescending(m => m.UtcDate)
				.Take(10)
				.Select(m => $"{m.UtcDate:dd.MM.yyyy}: {m.HomeTeam} {(m.Status == "FINISHED" ? $"{m.HomeScore}:{m.AwayScore}" : "vs")} {m.AwayTeam}")
				.ToListAsync(ct);
				var currentSquad = await scraper.GetSquadSummaryAsync("uk", ct);
				string clubContext =
	$"Club: FC Bukovyna Chernivtsi (Head Coach: Serhiy Shyshchenko, Honorary President: Andriy Safronyak, Chairman of the Supervisory Board & Owner: Volodymyr Dubynskyi, Stadium: SOU Bukovyna, Founded: 1958).\n" +
	$"Matches:\n{string.Join("\n", recentMatches)}\n\n" +
	$"Standings:\n{currentStandings}\n\n" +
	$"{currentSquad}";
				string qaPrompt = lang == "en"
				? $"FC Bukovyna fan question: «{text}».\n\nUse ONLY this verified club data:\n{clubContext}\n\nAnswer accurately in English."
				: $"Запитання вболівальника ФК «Буковина»: «{text}».\n\nСпирайся виключно на ці перевірені дані клубу:\n{clubContext}\n\nВідповідай точно та по суті українською мовою.";
				var answer = await analyst.GenerateInsightAsync(qaPrompt, lang, ct);
				await bot.SendMessage(chatId, answer, replyMarkup: keyboard, cancellationToken: ct);
				break;
		}
	}
	private static InlineKeyboardMarkup BuildKeyboard(string lang)
	{
		if (lang == "en")
		{
			return new InlineKeyboardMarkup(
			[
			[
InlineKeyboardButton.WithCallbackData("🔴 Live", "/live"),
InlineKeyboardButton.WithCallbackData("📅 Next Match", "/next"),
InlineKeyboardButton.WithCallbackData("🏁 Last Match", "/last")
],
[
InlineKeyboardButton.WithCallbackData("🗓 Schedule", "/schedule"),
InlineKeyboardButton.WithCallbackData("👥 Squad", "/squad")
],
[
InlineKeyboardButton.WithCallbackData("🏆 UPL Top 5", "/table"),
InlineKeyboardButton.WithCallbackData("📋 Full Table", "/fulltable")
],
[
InlineKeyboardButton.WithCallbackData("🇺🇦 Українська", "/lang")
]
			]);
		}
		return new InlineKeyboardMarkup(
		[
		[
InlineKeyboardButton.WithCallbackData("🔴 Live", "/live"),
InlineKeyboardButton.WithCallbackData("📅 Наступний матч", "/next"),
InlineKeyboardButton.WithCallbackData("🏁 Минулий матч", "/last")
],
[
InlineKeyboardButton.WithCallbackData("🗓 Календар", "/schedule"),
InlineKeyboardButton.WithCallbackData("👥 Склад команди", "/squad")
],
[
InlineKeyboardButton.WithCallbackData("🏆 Топ-5 УПЛ", "/table"),
InlineKeyboardButton.WithCallbackData("📋 Вся таблиця", "/fulltable")
],
[
InlineKeyboardButton.WithCallbackData("🇬🇧 English", "/lang")
]
		]);
	}
}