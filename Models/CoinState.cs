using System.Collections.Concurrent;

namespace Moon_Scanner.Models
{
    public class CoinState
    {
        public string Symbol { get; set; } = string.Empty;
        public decimal CurrentPrice { get; set; }
        // Зберігаємо тіки (Час, Ціна)
        public ConcurrentQueue<(DateTime Time, decimal Price)> PriceHistory { get; set; } = new();

        public bool IsInSpike { get; set; }
        public decimal BasePriceAtSpike { get; set; }
        public decimal PeakPrice { get; set; }
        public DateTime SpikeStartTime { get; set; }
        public bool IsLong { get; set; }
        public DateTime LastPeakUpdateTime { get; set; }

        public void AddTick(decimal price)
        {
            CurrentPrice = price;
            var now = DateTime.UtcNow;
            PriceHistory.Enqueue((now, price));

            // Тримаємо 2 секунд історії для бази 0.5с
            while (PriceHistory.TryPeek(out var oldest) && (now - oldest.Time).TotalSeconds > 2.0)
            {
                PriceHistory.TryDequeue(out _);
            }
        }

        public decimal GetBasePrice(double seconds)
        {
            var targetTime = DateTime.UtcNow.AddSeconds(-seconds);
            // Знаходимо найближчу ціну до вказаного мікро-вікна
            var point = PriceHistory.FirstOrDefault(p => p.Time >= targetTime);
            return point.Price != 0 ? point.Price : CurrentPrice;
        }

        public decimal GetMinPrice(double seconds)
        {
            var targetTime = DateTime.UtcNow.AddSeconds(-seconds);
            var points = PriceHistory.Where(p => p.Time >= targetTime).ToList();
            return points.Any() ? points.Min(p => p.Price) : CurrentPrice;
        }

        public decimal GetMaxPrice(double seconds)
        {
            var targetTime = DateTime.UtcNow.AddSeconds(-seconds);
            var points = PriceHistory.Where(p => p.Time >= targetTime).ToList();
            return points.Any() ? points.Max(p => p.Price) : CurrentPrice;
        }
    }
}
