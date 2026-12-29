\# BukovynaPulse — FC Bukovyna Chernivtsi Match Tracker \& AI Analyst (.NET 10)

!\[.NET 10 Build \& Test](https://github.com)



An automated Ukrainian Premier League (UPL) analytics backend and bilingual Telegram bot for \*\*FC Bukovyna Chernivtsi\*\* built with \*\*ASP.NET Core 10 (Minimal API)\*\*, \*\*PostgreSQL (EF Core)\*\*, \*\*AngleSharp HTML Scraping\*\*, and \*\*Google Gemini AI\*\*.



\## Key Features

\- \*\*Adaptive Live Match \& Goal Tracking:\*\* Dynamically adjusts polling interval from 15 minutes to \*\*1 minute\*\* during active matches (`IN\_PLAY` / `PAUSED`), detecting score changes in real time and broadcasting instant goal alerts with AI commentary.

\- \*\*Pre-Match Lineups \& Post-Match Protocols:\*\* Automatically broadcasts pre-match previews (2 hours before kick-off) and tactical lineup expectations (45 minutes before kick-off), plus full post-match reports with goalscorers, lineups, substitutions, and yellow cards.

\- \*\*Grounded AI Match Insights (Zero Hallucinations):\*\* Generates previews, post-match reviews, and fan Q\&A using \*\*Google Gemini API\*\* strictly grounded in verified club facts (Head Coach Serhiy Shyshchenko, Honorary President Andriy Safronyak, Owner Volodymyr Dubynskyi), live UPL standings, squad rosters, and match history.

\- \*\*Bilingual Interactive Telegram Bot (`UK` / `EN`):\*\* Features one-tap inline keyboard navigation (`CallbackQuery`), localized command menu (`SetMyCommands`), automatic AI protocol translation \& transliteration, and supports `/start`, `/live`, `/next`, `/last`, `/schedule`, `/squad`, `/table`, `/fulltable`, `/lang`, `/stats`, and free-text Q\&A.

\- \*\*Caching, Resilience \& Cloud Deployment:\*\* Uses `IMemoryCache` and Polly resilience policies (`Retry`, `Timeout`, `Circuit Breaker`), packaged in a multi-stage `Dockerfile` for 24/7 hosting (Render + Neon Serverless Postgres).



\## Tech Stack

\- \*\*Backend:\*\* C#, .NET 10, ASP.NET Core Minimal APIs, BackgroundService

\- \*\*Database:\*\* PostgreSQL (`Npgsql.EntityFrameworkCore.PostgreSQL`)

\- \*\*Data Extraction \& AI:\*\* AngleSharp HTML Parser, Google Gemini API

\- \*\*Messaging \& DevOps:\*\* Telegram.Bot SDK, Docker, Docker Compose, GitHub Actions CI/CD, .NET User Secrets

\- \*\*Testing:\*\* xUnit, EF Core In-Memory Database

\- \*\*Performance \& Resilience:\*\* IMemoryCache, Microsoft.Extensions.Http.Resilience (Polly)



\## Quick Start



1\. \*\*Start local PostgreSQL database:\*\*

&#x20;  ```bash

&#x20;  docker compose up -d

&#x20;  ```



2\. \*\*Configure API keys using .NET User Secrets:\*\*

&#x20;  ```bash

&#x20;  dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=bukovynapulse;Username=postgres;Password=postgrespassword" --project BukovynaPulse

&#x20;  dotnet user-secrets set "GeminiApiKey" "YOUR\_GEMINI\_API\_KEY" --project BukovynaPulse

&#x20;  dotnet user-secrets set "TelegramBotToken" "YOUR\_TELEGRAM\_BOT\_TOKEN" --project BukovynaPulse

&#x20;  dotnet user-secrets set "AdminChatId" "YOUR\_TELEGRAM\_CHAT\_ID" --project BukovynaPulse

&#x20;  ```



3\. \*\*Run tests and start the application:\*\*

&#x20;  ```bash

&#x20;  dotnet test

&#x20;  dotnet run --project BukovynaPulse

&#x20;  ```



