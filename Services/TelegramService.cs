using Telegram.Bot;
using System.Collections.Concurrent;

namespace Moon_Scanner.Services
{
    public class TelegramService
    {
        private readonly ITelegramBotClient _botClient;
        private readonly string _chatId;
        private readonly int? _threadId;
        private readonly ConcurrentQueue<string> _messageQueue = new();

        public TelegramService(string token, string chatId, int? threadId = null)
        {
            _botClient = new TelegramBotClient(token);
            _chatId = chatId;
            _threadId = threadId;
            Task.Run(BackgroundSenderLoop);
        }

        public void QueueMessage(string message) => _messageQueue.Enqueue(message);

        private async Task BackgroundSenderLoop()
        {
            while (true)
            {
                if (_messageQueue.TryDequeue(out var msg))
                {
                    try
                    {
                        await _botClient.SendMessage(
                            _chatId, msg,
                            messageThreadId: _threadId,
                            parseMode: Telegram.Bot.Types.Enums.ParseMode.Html);
                        await Task.Delay(3500); // Пауза 3.5с для лімітів
                    }
                    catch (Exception ex) { Console.WriteLine("TG Error: " + ex.Message); await Task.Delay(5000); }
                }
                await Task.Delay(100);
            }
        }

        public async Task SendAsync(string message)
        {
            try
            {
                await _botClient.SendMessage(
                    chatId: _chatId,
                    text: message,
                    messageThreadId: _threadId,
                    parseMode: Telegram.Bot.Types.Enums.ParseMode.Html
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Помилка відправки ТГ: {ex.Message}");
            }
        }
    }
}
