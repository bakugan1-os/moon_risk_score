namespace Moon_Scanner.Logic
{
    public class RiskInputs
    {
        public decimal? D24hPct { get; set; }
        public decimal? D3hPct { get; set; }
        public decimal? D1hPct { get; set; }
        public decimal? OiChangePct { get; set; }
        public decimal? FundingPct { get; set; }
        public decimal? Btc5mPct { get; set; }
        public decimal RollbackPct { get; set; }
        public decimal? LiquidationUsd { get; set; }
    }

    public class RiskResult
    {
        public int Score { get; set; }
        public string Verdict { get; set; } = "GREEN";
        public List<string> Reasons { get; set; } = new();
    }

    /// <summary>
    /// Risk-score за OI/funding/перегрівом — порт із scoring.py.
    /// Рахується ПІСЛЯ того, як HookAnalyzer уже визначив WIN/BE/LOSS,
    /// тож RollbackPct тут уже фінальний (не треба чекати/перевіряти час).
    /// </summary>
    public static class RiskScorer
    {
        public const decimal OiChangeThresholdPct = 5.0m;
        public const decimal D24hThresholdPct = 25.0m;
        public const decimal D3hThresholdPct = 15.0m;
        public const decimal D1hThresholdPct = 8.0m;
        public const decimal BtcThresholdPct = 1.5m;
        public const decimal FundingExtremePct = 0.05m;
        public const decimal RollbackMinPct = 30.0m;
        public const decimal LiquidationThresholdUsd = 500_000m;
        public const int GreenMaxScore = 2;
        public const int YellowMaxScore = 5;

        /// <param name="isLong">Напрямок ТРЕЙДУ (true = Long, false = Short) — тобто tradeSide == "Long",
        /// НЕ те саме, що CoinState.IsLong (там це напрямок самого руху ціни).</param>
        public static RiskResult Compute(bool isLong, RiskInputs m)
        {
            var reasons = new List<string>();
            int score = 0;

            if (m.OiChangePct is decimal oi)
            {
                if (oi >= OiChangeThresholdPct)
                {
                    score += 3;
                    reasons.Add($"OI зросло на {oi:F1}% — у рух заходять нові позиції, ризик продовження");
                }
                else if (oi <= -OiChangeThresholdPct)
                {
                    score -= 2;
                    reasons.Add($"OI впало на {Math.Abs(oi):F1}% — більше схоже на squeeze/закриття позицій");
                }
            }

            if (m.D24hPct is decimal d24)
            {
                decimal oh24 = isLong ? -d24 : d24;
                if (oh24 >= D24hThresholdPct)
                {
                    score += 2;
                    reasons.Add($"Монета вже перегріта за 24г ({d24:+0.0;-0.0}%)");
                }
            }

            if (m.D3hPct is decimal d3)
            {
                decimal oh3 = isLong ? -d3 : d3;
                if (oh3 >= D3hThresholdPct)
                {
                    score += 2;
                    reasons.Add($"Сильний рух за 3г ({d3:+0.0;-0.0}%)");
                }
            }

            if (m.D1hPct is decimal d1)
            {
                decimal oh1 = isLong ? -d1 : d1;
                if (oh1 >= D1hThresholdPct)
                {
                    score += 1;
                    reasons.Add($"Помітний рух за 1г ({d1:+0.0;-0.0}%)");
                }
            }

            if (m.RollbackPct < RollbackMinPct)
            {
                score += 2;
                reasons.Add($"Відкат лише {m.RollbackPct:F0}% — не дуже переконливо для подальшої сітки");
            }
            else if (m.RollbackPct >= 50)
            {
                score -= 2;
                reasons.Add($"Сильний відкат {m.RollbackPct:F0}% — хороший fade-сетап");
            }

            if (m.Btc5mPct is decimal btc)
            {
                if (isLong && btc <= -BtcThresholdPct)
                {
                    score += 2;
                    reasons.Add($"BTC різко дампить ({btc:+0.0;-0.0}% за 5м) — важче для long");
                }
                else if (!isLong && btc >= BtcThresholdPct)
                {
                    score += 2;
                    reasons.Add($"BTC різко пампить ({btc:+0.0;-0.0}% за 5м) — важче для short");
                }
            }

            if (m.FundingPct is decimal funding)
            {
                if (!isLong && funding >= FundingExtremePct)
                {
                    score += 2;
                    reasons.Add($"Funding сильно позитивний ({funding:+0.000;-0.000}%) — лонги переважають");
                }
                else if (isLong && funding <= -FundingExtremePct)
                {
                    score += 2;
                    reasons.Add($"Funding сильно негативний ({funding:+0.000;-0.000}%) — шорти переважають");
                }
            }

            if (m.LiquidationUsd is decimal liq && liq >= LiquidationThresholdUsd)
            {
                score += 2;
                reasons.Add($"Великі ліквідації підтверджують рух (${liq:N0})");
            }

            string verdict = score <= GreenMaxScore ? "GREEN" : score <= YellowMaxScore ? "YELLOW" : "RED";
            if (reasons.Count == 0) reasons.Add("Жодних додаткових факторів ризику не виявлено");

            return new RiskResult { Score = score, Verdict = verdict, Reasons = reasons };
        }
    }
}
