using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace BukovynaPulse;

public class BukovynaAnalystService(
	HttpClient httpClient,
	IConfiguration config,
	IMemoryCache cache,
	ILogger<BukovynaAnalystService> logger)
{
	private readonly string _apiKey = config["GeminiApiKey"] ?? string.Empty;

	private static string GetGeminiEndpointUrl()
	{
		string p1 = "generative";
		string p2 = "language";
		string domain = $"{p1}{p2}.googleapis.com";
		return $"https://{domain}/v1beta/openai/chat/completions";
	}

	public async Task<string> GenerateInsightAsync(string prompt, string lang = "uk", CancellationToken ct = default)
	{
		string systemInstruction = lang == "en"
			? "You are a passionate football analyst and fan of FC Bukovyna Chernivtsi (Yellow-Blacks). Verified club facts: Head Coach is Serhiy Shyshchenko, Honorary President is Andriy Safronyak, Chairman of the Supervisory Board and investor/owner is Volodymyr Dubynskyi, Home stadium is SOU Bukovyna (Chernivtsi). Never mention former coaches or former presidents (such as Vadym Zayats or Melnychuk) as current. Answer ONLY in English using transliterated player and club names. Keep it concise and engaging, max 4 short bullet points."
			: "Ти — пристрасний футбольний аналітик і вболівальник ФК «Буковина» (Чернівці, «жовто-чорні»). Перевірені факти клубу: головний тренер — Сергій Шищенко, почесний президент — Андрій Сафроняк, голова наглядової ради та інвестор/власник клубу — Володимир Дубинський, домашній стадіон — СОУ «Буковина» (Чернівці). Ніколи не згадуй колишніх тренерів чи колишніх президентів (зокрема Вадима Заяця або Мельничука) як чинних. Відповідай виключно українською мовою, лаконічно та емоційно, не більше 4 коротких пунктів.";

		return await CallGeminiAsync(systemInstruction, prompt, ct)
			   ?? (lang == "en"
				   ? "📊 Analysis is temporarily unavailable."
				   : "📊 Аналітика тимчасово недоступна.");
	}

	public async Task<string> TranslateMatchProtocolToEnglishAsync(string ukProtocolText, CancellationToken ct = default)
	{
		if (string.IsNullOrWhiteSpace(ukProtocolText)) return string.Empty;

		string cacheKey = $"en_protocol_v2_{ukProtocolText.GetHashCode()}";
		if (cache.TryGetValue(cacheKey, out string? cached) && !string.IsNullOrEmpty(cached))
			return cached;

		string systemInstruction =
			"Translate this Ukrainian football match protocol into clean English. " +
			"Transliterate Ukrainian player and club names accurately into English (e.g., Буковина -> Bukovyna, ЛНЗ -> LNZ, Українська Прем'єр-ліга -> Ukrainian Premier League, Голи -> Goals, Попередження -> Yellow cards, Склади команд -> Lineups, Бойчук -> Boychuk, Пеньков -> Penkov, Якубу -> Yakubu, Драмбаєв -> Drambaiev). " +
			"Keep exact emojis, punctuation, minutes, and line structure. Output ONLY the translated text.";

		var translated = await CallGeminiAsync(systemInstruction, ukProtocolText, ct);
		if (!string.IsNullOrWhiteSpace(translated))
		{
			cache.Set(cacheKey, translated, TimeSpan.FromHours(12));
			return translated;
		}

		return ukProtocolText;
	}

	private async Task<string?> CallGeminiAsync(string systemInstruction, string userPrompt, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(_apiKey))
		{
			logger.LogWarning("GeminiApiKey порожній у конфігурації!");
			return null;
		}

		try
		{
			var payload = new
			{
				model = "gemini-3.5-flash-lite",
				messages = new[]
				{
					new { role = "system", content = systemInstruction },
					new { role = "user", content = userPrompt }
				},
				temperature = 0.4
			};

			using var req = new HttpRequestMessage(HttpMethod.Post, GetGeminiEndpointUrl());
			req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
			req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

			using var res = await httpClient.SendAsync(req, ct);
			if (!res.IsSuccessStatusCode)
			{
				var errBody = await res.Content.ReadAsStringAsync(ct);
				logger.LogWarning("Gemini API повернув статус {Status}: {Err}", res.StatusCode, errBody);
				return null;
			}

			var json = await res.Content.ReadAsStringAsync(ct);
			using var doc = JsonDocument.Parse(json);
			return doc.RootElement
				.GetProperty("choices")[0]
				.GetProperty("message")
				.GetProperty("content")
				.GetString()?.Trim();
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Помилка виклику Gemini API");
			return null;
		}
	}
}
