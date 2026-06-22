using Binance.Net.Clients;
using CryptoExchange.Net.Objects.Sockets;
using CryptoExchange.Net.Sockets;
using Moon_Scanner.Logic;
using Moon_Scanner.Models;

namespace Moon_Scanner.Services
{
    public class BinanceSocketService
    {
        private readonly BinanceSocketClient _socketClient = new();
        private readonly List<CoinState> _coins = new();
        private readonly Dictionary<string, UpdateSubscription> _subscriptions = new Dictionary<string, UpdateSubscription>();
        public HookAnalyzer Analyzer { get; } = new HookAnalyzer();

        public async Task UpdateCoinsAsync(List<string> newSymbols)
        {
            var currentSymbols = _coins.Select(c => c.Symbol).ToList();

            // Видалення
            foreach (var symbol in currentSymbols.Except(newSymbols))
            {
                if (_subscriptions.TryGetValue(symbol, out var sub))
                {
                    await _socketClient.UnsubscribeAsync(sub);
                    _subscriptions.Remove(symbol);
                    _coins.RemoveAll(c => c.Symbol == symbol);
                }
            }

            // Додавання
            foreach (var symbol in newSymbols.Except(currentSymbols))
            {
                var state = new CoinState { Symbol = symbol };
                _coins.Add(state);
                var res = await _socketClient.UsdFuturesApi.ExchangeData.SubscribeToAggregatedTradeUpdatesAsync(symbol, data =>
                {
                    state.AddTick(data.Data.Price);
                    Analyzer.ProcessPrice(state);
                });
                if (res.Success)
                {
                    _subscriptions.Add(symbol, res.Data);
                }
            }
        }
    }
}