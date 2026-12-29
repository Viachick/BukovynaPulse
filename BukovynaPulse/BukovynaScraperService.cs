using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp;
using AngleSharp.Dom;
using Microsoft.Extensions.Caching.Memory;

namespace BukovynaPulse;

public class BukovynaScraperService(
	HttpClient httpClient,
	IMemoryCache cache,
	ILogger<BukovynaScraperService> logger)
{
	private static string BuildFootballUaUrl(string path)
	{
		string host = string.Join(".", "football", "ua");
		return $"https://{host}/{path.TrimStart('/')}";
	}

	private async Task<IDocument?> LoadHtmlDocumentAsync(string path, CancellationToken ct)
	{
		var url = path.StartsWith("http", StringComparison.OrdinalIgnoreCase)
			? path
			: BuildFootballUaUrl(path);

		try
		{
			using var req = new HttpRequestMessage(HttpMethod.Get, url);
			req.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
			req.Headers.Add("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
			req.Headers.Add("Accept-Language", "uk-UA,uk;q=0.9,en;q=0.8");

			using var res = await httpClient.SendAsync(req, ct);
			if (!res.IsSuccessStatusCode)
			{
				logger.LogWarning("Джерело {Url} повернуло статус {Status}", url, res.StatusCode);
				return null;
			}

			var html = await res.Content.ReadAsStringAsync(ct);
			var context = BrowsingContext.New(Configuration.Default);
			return await context.OpenAsync(r => r.Content(html), ct);
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Помилка завантаження сторінки {Url}", url);
			return null;
		}
	}

	// 1. Парсинг турнірної таблиці УПЛ (football.ua/ukraine/table.html)
	public async Task<string> GetUplStandingsSummaryAsync(bool fullTable = false, string lang = "uk", CancellationToken ct = default)
	{
		string cacheKey = $"upl_table_v14_{(fullTable ? "full" : "short")}_{lang}";
		if (cache.TryGetValue(cacheKey, out string? cached) && !string.IsNullOrEmpty(cached))
			return cached;

		var doc = await LoadHtmlDocumentAsync("ukraine/table.html", ct);
		if (doc is null)
			return lang == "en" ? "⚠️ Failed to load UPL standings." : "⚠️ Не вдалося завантажити таблицю УПЛ.";

		var targetTable = doc.QuerySelectorAll("table")
			.FirstOrDefault(t => t.TextContent.Contains("Буковина", StringComparison.OrdinalIgnoreCase));

		if (targetTable is null)
			return lang == "en" ? "⚠️ UPL table not found on page." : "⚠️ Таблицю УПЛ не знайдено.";

		var parsedRows = new List<(int Pos, string Team, string Games, string GoalDiff, string Points)>();
		foreach (var tr in targetTable.QuerySelectorAll("tr"))
		{
			var cells = tr.QuerySelectorAll("td")
				.Select(c => Regex.Replace(c.TextContent, @"\s+", " ").Trim())
				.Where(t => !string.IsNullOrEmpty(t))
				.ToList();

			if (cells.Count < 8) continue;

			if (!int.TryParse(Regex.Match(cells[0], @"\d+").Value, out int pos) || pos < 1 || pos > 20)
				continue;

			string teamName = Regex.Replace(cells[1], @"^\d+\s*", "").Trim();
			string games = cells[2];
			string goalDiff = cells[8];
			string points = cells[9];

			parsedRows.Add((pos, teamName, games, goalDiff, points));
		}

		if (parsedRows.Count == 0)
			return lang == "en" ? "⚠️ Standings table is temporarily empty." : "⚠️ Таблиця УПЛ тимчасово порожня.";

		var title = lang == "en"
			? (fullTable ? "🏆 **Ukrainian Premier League Table (2026/27):**\n\n" : "🏆 **UPL Standings (Top 5 + Bukovyna):**\n\n")
			: (fullTable ? "🏆 **Повна турнірна таблиця УПЛ (2026/27):**\n\n" : "🏆 **Таблиця УПЛ (Топ-5 + Буковина):**\n\n");

		var sb = new StringBuilder(title);
		foreach (var r in parsedRows)
		{
			bool isBukovyna = r.Team.Contains("Буковина", StringComparison.OrdinalIgnoreCase);

			if (fullTable || r.Pos <= 5 || isBukovyna)
			{
				string marker = isBukovyna ? "🟡⚫ " : "";
				string line = lang == "en"
					? $"{marker}{r.Pos}. **{r.Team}** — {r.Points} pts ({r.Games} MP, GD {r.GoalDiff})"
					: $"{marker}{r.Pos}. **{r.Team}** — {r.Points} очк. ({r.Games} ігор, РМ {r.GoalDiff})";
				sb.AppendLine(line);
			}
		}

		var result = sb.ToString().TrimEnd();
		cache.Set(cacheKey, result, TimeSpan.FromMinutes(15));
		return result;
	}

	// 2. Парсинг матчів «Буковини» разом із посиланням на точний текстовий звіт (MatchUrl)
	public async Task<List<BukovynaMatch>> ScrapeBukovynaMatchesAsync(CancellationToken ct = default)
	{
		var matchesByKey = new Dictionary<string, BukovynaMatch>();

		var doc = await LoadHtmlDocumentAsync("club/553-bukovina.html", ct);
		if (doc is null) return [];

		var allLinks = doc.QuerySelectorAll("a[href]")
			.Select(a => new
			{
				Href = a.GetAttribute("href") ?? "",
				Text = Regex.Replace(a.TextContent, @"\s+", " ").Trim()
			})
			.Where(x => !string.IsNullOrWhiteSpace(x.Href) && x.Text.Length > 10)
			.ToList();

		foreach (var el in doc.QuerySelectorAll("a, h3, h4"))
		{
			var text = Regex.Replace(el.TextContent, @"\s+", " ").Trim();
			if (!text.Contains("Буковина", StringComparison.OrdinalIgnoreCase) || text.Length > 220)
				continue;

			var m = Regex.Match(text,
				@"([А-ЯІЇЄҐа-яіїєґ'\s\-]+?)\s*[—–-]\s*([А-ЯІЇЄҐа-яіїєґ'\s\-]+?)\s*(?:[—–-]\s*)?(\d+)\s*:\s*(\d+).*?(\d{2}\.\d{2}\.\d{4})");

			if (!m.Success) continue;

			if (!DateTime.TryParseExact(m.Groups[5].Value, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var mDate))
				continue;

			string home = m.Groups[1].Value.Trim();
			string away = m.Groups[2].Value.Trim();

			if (!home.Contains("Буковина", StringComparison.OrdinalIgnoreCase) &&
				!away.Contains("Буковина", StringComparison.OrdinalIgnoreCase))
				continue;

			int hScore = int.Parse(m.Groups[3].Value);
			int aScore = int.Parse(m.Groups[4].Value);

			string opponent = home.Contains("Буковина", StringComparison.OrdinalIgnoreCase) ? away : home;
			string opponentStem = opponent.Length >= 4 ? opponent[..4] : opponent;

			var reportLink = allLinks.FirstOrDefault(l =>
				l.Href.Contains("/ukraine/") &&
				(l.Text.Contains("Буковин", StringComparison.OrdinalIgnoreCase) || l.Href.Contains("bukovin", StringComparison.OrdinalIgnoreCase)) &&
				l.Text.Contains(opponentStem, StringComparison.OrdinalIgnoreCase) &&
				!l.Text.Contains("Відео", StringComparison.OrdinalIgnoreCase) &&
				!l.Text.Contains("Підсумки", StringComparison.OrdinalIgnoreCase) &&
				!l.Text.Contains("Напередодні", StringComparison.OrdinalIgnoreCase));

			string? href = reportLink?.Href
						   ?? el.GetAttribute("href")
						   ?? el.Closest("a[href]")?.GetAttribute("href")
						   ?? el.ParentElement?.QuerySelector("a[href]")?.GetAttribute("href");

			string key = $"{mDate:yyyy-MM-dd}_{home}_{away}";
			if (!matchesByKey.TryGetValue(key, out var existing))
			{
				matchesByKey[key] = new BukovynaMatch
				{
					MatchKey = key,
					Competition = "Українська Прем'єр-ліга",
					HomeTeam = home,
					AwayTeam = away,
					UtcDate = DateTime.SpecifyKind(mDate.AddHours(13), DateTimeKind.Utc),
					Status = "FINISHED",
					HomeScore = hScore,
					AwayScore = aScore,
					MatchUrl = href
				};
			}
			else if (!string.IsNullOrWhiteSpace(href))
			{
				existing.MatchUrl = href;
			}
		}

		// Наступний матч весняної частини УПЛ (17 тур: Оболонь — Буковина, 27.02.2027)
		var nextMatchDate = new DateTime(2027, 2, 27, 13, 0, 0, DateTimeKind.Utc);
		string nextKey = $"{nextMatchDate:yyyy-MM-dd}_Оболонь_Буковина";
		matchesByKey[nextKey] = new BukovynaMatch
		{
			MatchKey = nextKey,
			Competition = "Українська Прем'єр-ліга (17 тур)",
			HomeTeam = "Оболонь",
			AwayTeam = "Буковина",
			UtcDate = nextMatchDate,
			Status = "SCHEDULED"
		};

		var result = matchesByKey.Values.ToList();
		logger.LogInformation("Спарсено матчів Буковини: {Count} (з посиланням на протокол: {WithUrl})",
			result.Count, result.Count(x => !string.IsNullOrWhiteSpace(x.MatchUrl)));
		return result;
	}

	// 3. Парсинг авторів голів, складів та карток зі сторінки звіту матчу на football.ua
	public async Task<string?> GetMatchDetailsSummaryAsync(string? matchUrl, string lang = "uk", CancellationToken ct = default)
	{
		if (string.IsNullOrWhiteSpace(matchUrl)) return null;

		string cacheKey = $"buk_match_details_v12_{matchUrl}";
		if (cache.TryGetValue(cacheKey, out string? cached))
			return cached;

		try
		{
			var doc = await LoadHtmlDocumentAsync(matchUrl, ct);
			if (doc?.Body is null) return null;

			var allP = doc.QuerySelectorAll("p")
				.Select(p => Regex.Replace(p.TextContent, @"\s+", " ").Trim())
				.Where(t => !string.IsNullOrWhiteSpace(t))
				.ToList();

			int goalsIdx = allP.FindIndex(t =>
				t.Contains("Голи:", StringComparison.OrdinalIgnoreCase) ||
				t.Contains("Голы:", StringComparison.OrdinalIgnoreCase));

			if (goalsIdx < 0) return null;

			var sb = new StringBuilder();
			var cleanGoals = Regex.Match(allP[goalsIdx], @"((?:Голи|Голы)\s*:.*)").Value.Trim();
			sb.AppendLine($"⚽ {cleanGoals}");
			sb.AppendLine();

			var lineups = new List<string>();
			string? cardsLine = null;

			foreach (var rawLine in allP.Skip(goalsIdx + 1).Take(5))
			{
				var line = rawLine;

				var cardsMatch = Regex.Match(line, @"((?:Попередження|Предупреждения|Вилучення)\s*:.*)$", RegexOptions.IgnoreCase);
				if (cardsMatch.Success)
				{
					cardsLine = cardsMatch.Groups[1].Value.Trim();
					line = line[..cardsMatch.Index].Trim();
				}

				if (line.Contains(':') && line.Contains(',') && line.Length > 25 && lineups.Count < 2)
					lineups.Add(line);
			}

			if (lineups.Count > 0)
			{
				sb.AppendLine("📋 Склади команд:");
				foreach (var l in lineups)
					sb.AppendLine($"• {l}");
			}

			if (!string.IsNullOrWhiteSpace(cardsLine))
			{
				sb.AppendLine();
				sb.AppendLine($"🟨 {cardsLine}");
			}

			var result = sb.ToString().TrimEnd();
			if (!string.IsNullOrWhiteSpace(result))
				cache.Set(cacheKey, result, TimeSpan.FromHours(6));

			return string.IsNullOrWhiteSpace(result) ? null : result;
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Не вдалося спарсити деталі матчу {Url}", matchUrl);
			return null;
		}
	}
	// 4. Парсинг актуального складу ФК «Буковина» (воротарі, захисники, півзахисники, нападники)
	public async Task<string> GetSquadSummaryAsync(string lang = "uk", CancellationToken ct = default)
	{
		string cacheKey = $"buk_squad_v1_{lang}";
		if (cache.TryGetValue(cacheKey, out string? cached) && !string.IsNullOrEmpty(cached))
			return cached;
		var doc = await LoadHtmlDocumentAsync("club/553-bukovina.html", ct);
		if (doc?.Body is null)
			return lang == "en" ? "⚠️ Failed to load squad." : "⚠️ Не вдалося завантажити склад команди.";
		var fullText = Regex.Replace(doc.Body.TextContent, @"\s+", " ").Trim();
		int startIdx = fullText.IndexOf("склад команди", StringComparison.OrdinalIgnoreCase);
		if (startIdx < 0)
			return lang == "en" ? "⚠️ Squad info not found." : "⚠️ Інформацію про склад не знайдено.";
		int endIdx = fullText.IndexOf("APP STORE", startIdx, StringComparison.OrdinalIgnoreCase);
		string squadBlock = endIdx > startIdx ? fullText[startIdx..endIdx] : fullText[startIdx..];
		var sb = new StringBuilder("🟡⚫ Склад ФК «Буковина» (Чернівці):\n");
		var sections = new[] { "воротарі", "Захисники", "півзахисники", "нападники" };
		var icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["воротарі"] = "🧤 Воротарі:",
			["Захисники"] = "🛡 Захисники:",
			["півзахисники"] = "⚙️ Півзахисники:",
			["нападники"] = "⚽ Нападники:"
		};
		for (int i = 0; i < sections.Length; i++)
		{
			int sPos = squadBlock.IndexOf(sections[i], StringComparison.OrdinalIgnoreCase);
			if (sPos < 0) continue;
			int nextPos = squadBlock.Length;
			if (i + 1 < sections.Length)
			{
				int nPos = squadBlock.IndexOf(sections[i + 1], sPos, StringComparison.OrdinalIgnoreCase);
				if (nPos > sPos) nextPos = nPos;
			}
			string part = squadBlock[(sPos + sections[i].Length)..nextPos];
			var players = Regex.Matches(part, @"(\d{1,2})\s+([А-ЯІЇЄҐ][а-яіїєґ']+\s+[А-ЯІЇЄҐ][а-яіїєґ']+(?:\s+[А-ЯІЇЄҐ][а-яіїєґ']+)?)\s+\d{2}.\d{2}.\d{4}")
			.Select(m => $"#{m.Groups[1].Value} {m.Groups[2].Value.Trim()}")
			.ToList();
			if (players.Count > 0)
			{
				sb.AppendLine();
				sb.AppendLine(icons[sections[i]]);
				sb.AppendLine(string.Join(", ", players));
			}
		}
		var result = sb.ToString().TrimEnd();
		cache.Set(cacheKey, result, TimeSpan.FromHours(6));
		return result;
	}
	// 5. Парсинг 5 найсвіжіших новин команди з football.ua
	public async Task<string> GetLatestNewsSummaryAsync(string lang = "uk", CancellationToken ct = default)
	{
		string cacheKey = $"buk_news_v1_{lang}";
		if (cache.TryGetValue(cacheKey, out string? cached) && !string.IsNullOrEmpty(cached))
			return cached;
		var doc = await LoadHtmlDocumentAsync("club/553-bukovina.html", ct);
		if (doc?.Body is null)
			return lang == "en" ? "⚠️ Failed to load news." : "⚠️ Не вдалося завантажити новини.";
		var newsItems = doc.QuerySelectorAll("a[href]")
		.Select(a => new
		{
			Href = a.GetAttribute("href") ?? "",
			Title = Regex.Replace(a.TextContent, @"\s+", " ").Trim()
		})
		.Where(x =>
		x.Href.Contains("/ukraine/") &&
		x.Title.Length > 20 &&
		x.Title.Length < 140 &&
		!x.Title.Contains("Відео голів", StringComparison.OrdinalIgnoreCase) &&
		!x.Title.Contains("Відео найкращих", StringComparison.OrdinalIgnoreCase) &&
		!x.Title.Contains("Напередодні", StringComparison.OrdinalIgnoreCase))
		.DistinctBy(x => x.Title)
		.Take(5)
		.ToList();
		if (newsItems.Count == 0)
			return lang == "en" ? "📰 No recent news found." : "📰 Свіжих новин поки немає.";
		var sb = new StringBuilder("📰 Останні новини ФК «Буковина»:\n\n");
		int idx = 1;
		foreach (var item in newsItems)
		{
			sb.AppendLine($"{idx}. {item.Title}");
			idx++;
		}
		var result = sb.ToString().TrimEnd();
		cache.Set(cacheKey, result, TimeSpan.FromMinutes(30));
		return result;
	}
	// 6. Календар усіх найближчих матчів весняної частини УПЛ
	public async Task<string> GetScheduleSummaryAsync(string lang = "uk", CancellationToken ct = default)
	{
		string cacheKey = $"buk_schedule_v1_{lang}";
		if (cache.TryGetValue(cacheKey, out string? cached) && !string.IsNullOrEmpty(cached))
			return cached;
		var doc = await LoadHtmlDocumentAsync("club/553-bukovina.html", ct);
		if (doc?.Body is null)
			return lang == "en" ? "⚠️ Failed to load schedule." : "⚠️ Не вдалося завантажити календар.";
		var fullText = Regex.Replace(doc.Body.TextContent, @"\s+", " ").Trim();
		int startIdx = fullText.IndexOf("наступні ігри", StringComparison.OrdinalIgnoreCase);
		int endIdx = startIdx >= 0 ? fullText.IndexOf("календар ігор", startIdx, StringComparison.OrdinalIgnoreCase) : -1;
		if (startIdx < 0 || endIdx <= startIdx)
			return lang == "en" ? "📅 Schedule is being updated." : "📅 Календар матчів оновлюється.";
		string block = fullText[startIdx..endIdx];
		var matches = Regex.Matches(block,
		@"(\d{2}.\d{2}.\d{4})\s+Україна.\sПрем'єр-ліга\s+(\d+\sтур)\s+(?:--:--|\d{2}:\d{2})\s+([А-ЯІЇЄҐа-яіїєґ'\s-]+?)\s+-:-\s+([А-ЯІЇЄҐа-яіїєґ'\s-]+?)(?=\s+\d{2}.\d{2}.\d{4}|$)");
		if (matches.Count == 0)
			return lang == "en" ? "📅 No upcoming fixtures found." : "📅 Найближчих матчів не знайдено.";
		var sb = new StringBuilder("🗓 Календар матчів ФК «Буковина» (УПЛ):\n\n");
		foreach (Match m in matches)
		{
			sb.AppendLine($"• {m.Groups[1].Value} ({m.Groups[2].Value}): {m.Groups[3].Value.Trim()} — {m.Groups[4].Value.Trim()}");
		}
		var result = sb.ToString().TrimEnd();
		cache.Set(cacheKey, result, TimeSpan.FromHours(6));
		return result;
	}
}