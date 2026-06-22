using Moon_Scanner.Models;

namespace Moon_Scanner.Logic
{
    public class HookAnalyzer
    {
        public event Action<CoinState, string, decimal, decimal>? OnHookFinished;
        private readonly Dictionary<string, DateTime> _cooldowns = new();

        public void ProcessPrice(CoinState coin)
        {
            if (_cooldowns.TryGetValue(coin.Symbol, out var lastFinish))
            {
                if ((DateTime.UtcNow - lastFinish).TotalSeconds < 2.0) return;
            }

            decimal currentPrice = coin.CurrentPrice;
            if (!coin.IsInSpike)
            {
                decimal base05 = coin.GetBasePrice(0.5);
                decimal diff = base05 == 0 ? 0 : ((currentPrice - base05) / base05) * 100;

                // ДЕТЕКТ (Палка > 3% за 0.5с)
                if (Math.Abs(diff) >= 3.0m)
                {
                    coin.IsInSpike = true;
                    coin.IsLong = diff > 0;
                    coin.BasePriceAtSpike = base05;
                    coin.PeakPrice = currentPrice;
                    coin.SpikeStartTime = DateTime.UtcNow;
                    coin.LastPeakUpdateTime = DateTime.UtcNow; // Фіксуємо час першого піку
                }
            }
            // СУПРОВІД ТА ЗАХИСТ ВІД ДРУГОЇ ПАЛКИ
            else
            {
                double elapsed = (DateTime.UtcNow - coin.SpikeStartTime).TotalSeconds;
                double msSinceLastPeak = (DateTime.UtcNow - coin.LastPeakUpdateTime).TotalMilliseconds;

                // Перевірка: чи ціна оновлює пік (палка росте далі)
                bool isMovingFurther = (coin.IsLong && currentPrice > coin.PeakPrice) ||
                                       (!coin.IsLong && currentPrice < coin.PeakPrice);

                if (isMovingFurther)
                {
                    // ЗАХИСТ: Оновлюємо пік ТІЛЬКИ якщо імпульс не зупинявся більше ніж на 100мс
                    // Якщо палка "завмерла" на 0.1с - ми її заморожуємо і чекаємо відкат
                    if (msSinceLastPeak < 100)
                    {
                        coin.PeakPrice = currentPrice;
                        coin.LastPeakUpdateTime = DateTime.UtcNow;
                        return;
                    }
                }

                // РОЗРАХУНОК РОЛБЕКУ ВІД ЗАМОРОЖЕНОГО ПІКУ
                decimal spikeSize = Math.Abs(coin.PeakPrice - coin.BasePriceAtSpike);
                decimal spikePercent = (spikeSize / coin.BasePriceAtSpike) * 100;
                decimal rollback = spikeSize == 0 ? 0 : (Math.Abs(coin.PeakPrice - currentPrice) / spikeSize) * 100;

                if (rollback > 10 && elapsed > 0.05)
                {
                    Finish(coin, "WIN", spikePercent, rollback);
                }
                else if (elapsed >= 0.5)
                {
                    string res = rollback > 5 ? "BE" : "LOSS";
                    Finish(coin, res, spikePercent, rollback);
                }
            }
        }

        private void Finish(CoinState coin, string result, decimal spike, decimal rollback)
        {
            OnHookFinished?.Invoke(coin, result, spike, rollback);
            coin.IsInSpike = false;
            _cooldowns[coin.Symbol] = DateTime.UtcNow;
        }
    }
}