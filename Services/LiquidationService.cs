using Binance.Net.Clients;
using Binance.Net.Enums;
using System.Collections.Concurrent;

namespace Moon_Scanner.Services
{
    public class LiquidationService
    {
        private readonly BinanceSocketClient _socketClient = new();

        // Symbol -> черга (Time, Side, Notional)
        private readonly ConcurrentDictionary<
            string,
            ConcurrentQueue<(DateTime Time, OrderSide Side, decimal Notional)>> _data = new();

        public async Task StartAsync()
        {
            var res = await _socketClient.UsdFuturesApi.ExchangeData
                .SubscribeToAllLiquidationUpdatesAsync(ev =>
                {
                    var liq = ev.Data;
                    decimal notional = liq.AveragePrice * liq.QuantityFilled;
                    if (notional <= 0) return;

                    var queue = _data.GetOrAdd(
                        liq.Symbol,
                        _ => new ConcurrentQueue<(DateTime, OrderSide, decimal)>());

                    var now = DateTime.UtcNow;
                    queue.Enqueue((now, liq.Side, notional));

                    // Тримаємо тільки 30-хвилинне вікно (з запасом)
                    var cutoff = now.AddMinutes(-30);
                    while (queue.TryPeek(out var oldest) && oldest.Time < cutoff)
                        queue.TryDequeue(out _);
                });

            if (!res.Success)
                Console.WriteLine($"[LiquidationService] Помилка підписки: {res.Error}");
            else
                Console.WriteLine("[LiquidationService] Підписка на ліквідації активна.");
        }

        /// <summary>
        /// Сума notional value (price*qty) ліквідацій вказаного боку за windowMinutes хвилин.
        /// OrderSide.Sell = ліквідація LONG-позицій (ціна падала).
        /// OrderSide.Buy  = ліквідація SHORT-позицій (ціна зростала).
        /// </summary>
        public decimal GetRecentLiquidationUsd(string symbol, int windowMinutes, OrderSide side)
        {
            if (!_data.TryGetValue(symbol, out var queue)) return 0m;
            var cutoff = DateTime.UtcNow.AddMinutes(-windowMinutes);
            return queue
                .Where(e => e.Time >= cutoff && e.Side == side)
                .Sum(e => e.Notional);
        }
    }
}
