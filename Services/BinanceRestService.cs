using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Moon_Scanner.Services
{
    /// <summary>
    /// Окремий від WebSocket-сервісу. Тільки публічні REST-ендпоінти
    /// Binance Futures (без API-ключа) — для risk-score шару.
    /// Викликається тільки коли вже стався hook-event, тож запитів мало.
    /// </summary>
    public class BinanceRestService
    {
        private static readonly HttpClient _http = new() { BaseAddress = new Uri("https://fapi.binance.com") };

        public async Task<Dictionary<string, decimal>> GetFundingAllAsync()
        {
            var result = new Dictionary<string, decimal>();
            try
            {
                var json = await _http.GetStringAsync("/fapi/v1/premiumIndex");
                var arr = JArray.Parse(json);
                foreach (var item in arr)
                {
                    var symbol = item["symbol"]?.ToString();
                    if (symbol != null &&
                        decimal.TryParse(item["lastFundingRate"]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var rate))
                        result[symbol] = rate * 100;
                }
            }
            catch (Exception ex) { Console.WriteLine($"[BinanceRest] funding error: {ex.Message}"); }
            return result;
        }

        public async Task<decimal?> GetOiChangePctAsync(string symbol, int windowMinutes)
        {
            try
            {
                int periods = Math.Max(2, windowMinutes / 5 + 1);
                var json = await _http.GetStringAsync(
                    $"/futures/data/openInterestHist?symbol={symbol}&period=5m&limit={periods}");
                var arr = JArray.Parse(json);
                if (arr.Count < 2) return null;
                decimal oldest = decimal.Parse(arr.First()["sumOpenInterest"]!.ToString(), CultureInfo.InvariantCulture);
                decimal newest = decimal.Parse(arr.Last()["sumOpenInterest"]!.ToString(), CultureInfo.InvariantCulture);
                if (oldest == 0) return null;
                return (newest - oldest) / oldest * 100;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[BinanceRest] OI error для {symbol}: {ex.Message}");
                return null;
            }
        }

        public async Task<decimal?> Get24hChangePctAsync(string symbol)
        {
            try
            {
                var json = await _http.GetStringAsync($"/fapi/v1/ticker/24hr?symbol={symbol}");
                var obj = JObject.Parse(json);
                if (decimal.TryParse(obj["priceChangePercent"]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                    return pct;
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[BinanceRest] 24h error для {symbol}: {ex.Message}");
                return null;
            }
        }

        /// <summary>% зміни між першою і останньою свічкою — для d1h/d3h/btc5m.</summary>
        public async Task<decimal?> GetKlineChangePctAsync(string symbol, string interval, int limit)
        {
            try
            {
                var json = await _http.GetStringAsync(
                    $"/fapi/v1/klines?symbol={symbol}&interval={interval}&limit={limit}");
                var arr = JArray.Parse(json);
                if (arr.Count < 2) return null;
                decimal firstClose = decimal.Parse(arr.First()[4]!.ToString(), CultureInfo.InvariantCulture);
                decimal lastClose = decimal.Parse(arr.Last()[4]!.ToString(), CultureInfo.InvariantCulture);
                if (firstClose == 0) return null;
                return (lastClose - firstClose) / firstClose * 100;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[BinanceRest] kline error для {symbol}: {ex.Message}");
                return null;
            }
        }
    }
}

