using Moon_Scanner.Services;
using Moon_Scanner.Logic;
using Binance.Net.Enums;
using Microsoft.Extensions.Configuration;
using System.Text;

// НАЛАШТУВАННЯ КОНСОЛІ (Українська мова)
Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

// --- КОНФІГУРАЦІЯ ---
var cfgPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
if (!File.Exists(cfgPath))
{
    Console.WriteLine("[!] appsettings.json не знайдений.");
    Console.WriteLine("    Скопіюй appsettings.example.json → appsettings.json і заповни значення.");
    return;
}

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .Build();

string tgToken = config["TelegramBotToken"]
    ?? throw new InvalidOperationException("TelegramBotToken не заданий у appsettings.json");
string tgChat = config["TelegramChatId"]
    ?? throw new InvalidOperationException("TelegramChatId не заданий у appsettings.json");

var tierConfigs = new Dictionary<string, (string File, int? ThreadId, string Label)>();
foreach (var section in config.GetSection("Tiers").GetChildren())
{
    string? file  = section["SymbolsFile"];
    string? label = section["Label"];
    int? tId = int.TryParse(section["ThreadId"], out int tid) && tid != 0 ? tid : null;
    if (file is not null && label is not null)
        tierConfigs[section.Key] = (file, tId, label);
}

// Запуск:
//   dotnet run -- low     (3-10x)
//   dotnet run -- mid     (11-30x)
//   dotnet run -- high    (31x+)
if (args.Length == 0 || !tierConfigs.ContainsKey(args[0]))
{
    Console.WriteLine("Використання: dotnet run -- low | mid | high");
    foreach (var (key, t) in tierConfigs)
        Console.WriteLine($"  {key,-4} -> {t.File} ({t.Label})");
    return;
}

var tier = tierConfigs[args[0]];
string symbolsFile = tier.File;
string tierLabel   = tier.Label;
int? threadId      = tier.ThreadId;

Console.WriteLine($"=== MOON SCANNER RISK [{tierLabel}] ЗАПУЩЕНО ===");

TelegramService? telegram = null;

try
{
    telegram     = new TelegramService(tgToken, tgChat, threadId);
    var binance  = new BinanceSocketService();
    var riskRest = new BinanceRestService();
    var liqService = new LiquidationService();
    using var history = new HistoryStore();

    await liqService.StartAsync();

    // ЛОГІКА ХУКА
    binance.Analyzer.OnHookFinished += (c, res, s, r) => {
        string tradeSide = c.IsLong ? "Short" : "Long";

        // Єдине повідомлення: risk-score + блок історії.
        _ = Task.Run(async () => {
            try
            {
                var oiTask      = riskRest.GetOiChangePctAsync(c.Symbol, 15);
                var d24Task     = riskRest.Get24hChangePctAsync(c.Symbol);
                var d3Task      = riskRest.GetKlineChangePctAsync(c.Symbol, "1h", 4);
                var d1Task      = riskRest.GetKlineChangePctAsync(c.Symbol, "1h", 2);
                var btcTask     = riskRest.GetKlineChangePctAsync("BTCUSDT", "5m", 2);
                var fundingTask = riskRest.GetFundingAllAsync();

                await Task.WhenAll(oiTask, d24Task, d3Task, d1Task, btcTask, fundingTask);

                var fundingAll = await fundingTask;
                decimal? funding = fundingAll.TryGetValue(c.Symbol, out var fr) ? fr : null;

                // tradeSide=="Long" → ціна впала → ліквідовані LONG-позиції (Side=Sell)
                // tradeSide=="Short" → ціна зросла → ліквідовані SHORT-позиції (Side=Buy)
                var liqSide = tradeSide == "Long" ? OrderSide.Sell : OrderSide.Buy;
                decimal liqUsd = liqService.GetRecentLiquidationUsd(c.Symbol, 15, liqSide);

                // Статистика ПОПЕРЕДНІХ подій (до InsertEvent)
                var stats = history.GetSymbolStats(c.Symbol);

                var inputs = new RiskInputs
                {
                    OiChangePct    = await oiTask,
                    D24hPct        = await d24Task,
                    D3hPct         = await d3Task,
                    D1hPct         = await d1Task,
                    Btc5mPct       = await btcTask,
                    FundingPct     = funding,
                    RollbackPct    = r,
                    LiquidationUsd = liqUsd > 0 ? liqUsd : null,
                };

                var risk = RiskScorer.Compute(tradeSide == "Long", inputs);
                string verdictEmoji = risk.Verdict switch { "GREEN" => "🟢", "YELLOW" => "🟡", _ => "🔴" };

                var sb = new StringBuilder();
                sb.AppendLine($"{verdictEmoji} Risk-score #{c.Symbol}: <b>{risk.Verdict}</b> ({risk.Score})");
                foreach (var reason in risk.Reasons) sb.AppendLine($"• {reason}");
                sb.AppendLine();
                sb.Append(BuildHistoryLine(c.Symbol, stats));

                telegram?.QueueMessage(sb.ToString());

                // Зберігаємо поточну подію в базу вже після відправки
                history.InsertEvent(c.Symbol, tradeSide, s, r, res, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[RiskScore] помилка для {c.Symbol}: {ex.Message}");
            }
        });
    };

    // ЗАПУСК
    Console.WriteLine($"[Система] Читання монет з {symbolsFile}...");
    var symbols = LoadSymbolsFromFile(symbolsFile);

    if (symbols.Count == 0)
    {
        Console.WriteLine($"[!] Файл {symbolsFile} порожній або не знайдений! Запусти LeverageClassifier спочатку.");
        return;
    }

    await telegram.SendAsync($"🟢 <b>Moon_Scanner [{tierLabel}] ЗАПУЩЕНО</b>\nСлухаю {symbols.Count} монет.");

    await binance.UpdateCoinsAsync(symbols);

    Console.WriteLine($"[OK] Бот [{tierLabel}] працює. Монет: {symbols.Count}.");

    // Раз на 3 хв перечитує файл — підхоплює зміни без перезапуску
    DateTime nextUpdate = DateTime.Now.AddMinutes(3);

    while (true)
    {
        if (DateTime.Now >= nextUpdate)
        {
            try
            {
                var freshSymbols = LoadSymbolsFromFile(symbolsFile);
                if (freshSymbols.Count > 0)
                    await binance.UpdateCoinsAsync(freshSymbols);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Помилка оновлення: " + ex.Message);
            }
            nextUpdate = DateTime.Now.AddMinutes(3);
        }

        await Task.Delay(1000);
    }
}
catch (Exception ex)
{
    Console.WriteLine($"[FATAL ERROR]: {ex.Message}");
    if (telegram != null)
        await telegram.SendAsync($"🔴 <b>КРИТИЧНА ПОМИЛКА [{tierLabel}]:</b>\n{ex.Message}");

    Console.WriteLine("Натисніть будь-яку клавішу для виходу...");
    Console.ReadKey();
}

static string BuildHistoryLine(string symbol, SymbolStats stats)
{
    if (stats.TotalEvents == 0)
        return $"📋 Перша зафіксована подія по #{symbol}";

    int winRate = stats.Wins * 100 / stats.TotalEvents;
    string streak = stats.CurrentStreakCount > 0
        ? $"{stats.CurrentStreakCount} {stats.CurrentStreakResult} поспіль"
        : "—";
    string ago = stats.TimeSinceLast.HasValue
        ? FormatTimeSpan(stats.TimeSinceLast.Value)
        : "—";

    return $"📋 #{symbol}: {stats.TotalEvents} подій, win {winRate}%, " +
           $"серія: {streak}, попередній спайк {ago} тому";
}

static string FormatTimeSpan(TimeSpan ts)
{
    if (ts.TotalMinutes < 1)  return $"{(int)ts.TotalSeconds}с";
    if (ts.TotalHours   < 1)  return $"{(int)ts.TotalMinutes}хв";
    if (ts.TotalDays    < 1)  return $"{(int)ts.TotalHours}г {ts.Minutes}хв";
    return $"{(int)ts.TotalDays}д {ts.Hours}г";
}

static List<string> LoadSymbolsFromFile(string path)
{
    if (!File.Exists(path)) return new List<string>();
    return File.ReadAllLines(path)
        .Select(s => s.Trim().ToUpperInvariant())
        .Where(s => s.Length > 0 && !s.StartsWith("#"))
        .Distinct()
        .ToList();
}
