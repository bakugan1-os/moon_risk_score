using Microsoft.Data.Sqlite;
using System.Globalization;

namespace Moon_Scanner.Services
{
    public class SymbolStats
    {
        public int TotalEvents { get; set; }
        public int Wins { get; set; }
        public int Bes { get; set; }
        public int Losses { get; set; }
        public int CurrentStreakCount { get; set; }
        public string CurrentStreakResult { get; set; } = "";
        public TimeSpan? TimeSinceLast { get; set; }
    }

    public class HistoryStore : IDisposable
    {
        private readonly SqliteConnection _conn;
        private readonly object _lock = new();

        public HistoryStore(string dbPath = "history.db")
        {
            _conn = new SqliteConnection($"Data Source={dbPath}");
            _conn.Open();
            ExecNonQuery("""
                CREATE TABLE IF NOT EXISTS Events (
                    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                    Symbol      TEXT NOT NULL,
                    Side        TEXT NOT NULL,
                    SpikePct    REAL NOT NULL,
                    RollbackPct REAL NOT NULL,
                    Result      TEXT NOT NULL,
                    Timestamp   TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_sym_ts ON Events(Symbol, Timestamp);
                """);
        }

        public void InsertEvent(string symbol, string side, decimal spikePct,
                                decimal rollbackPct, string result, DateTime timestamp)
        {
            lock (_lock)
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText =
                    "INSERT INTO Events(Symbol,Side,SpikePct,RollbackPct,Result,Timestamp) " +
                    "VALUES($sym,$side,$sp,$rb,$res,$ts)";
                cmd.Parameters.AddWithValue("$sym",  symbol);
                cmd.Parameters.AddWithValue("$side", side);
                cmd.Parameters.AddWithValue("$sp",   (double)spikePct);
                cmd.Parameters.AddWithValue("$rb",   (double)rollbackPct);
                cmd.Parameters.AddWithValue("$res",  result);
                cmd.Parameters.AddWithValue("$ts",
                    timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Повертає статистику по всіх ПОПЕРЕДНІХ подіях для монети.
        /// Викликати до InsertEvent — поточна подія ще не в базі.
        /// </summary>
        public SymbolStats GetSymbolStats(string symbol)
        {
            lock (_lock)
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText =
                    "SELECT Result, Timestamp FROM Events " +
                    "WHERE Symbol=$sym ORDER BY Timestamp DESC";
                cmd.Parameters.AddWithValue("$sym", symbol);

                var stats = new SymbolStats();
                string? streakResult = null;
                bool streakActive = true;
                bool isFirst = true;

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string result = reader.GetString(0);
                    string tsStr  = reader.GetString(1);

                    if (isFirst)
                    {
                        if (DateTime.TryParse(tsStr, null,
                                DateTimeStyles.RoundtripKind, out var dt))
                            stats.TimeSinceLast = DateTime.UtcNow - dt;
                        isFirst = false;
                    }

                    stats.TotalEvents++;
                    if      (result == "WIN")  stats.Wins++;
                    else if (result == "BE")   stats.Bes++;
                    else if (result == "LOSS") stats.Losses++;

                    if (streakActive)
                    {
                        if (streakResult is null)
                        {
                            streakResult = result;
                            stats.CurrentStreakResult = result;
                            stats.CurrentStreakCount  = 1;
                        }
                        else if (result == streakResult)
                        {
                            stats.CurrentStreakCount++;
                        }
                        else
                        {
                            streakActive = false;
                        }
                    }
                }

                return stats;
            }
        }

        private void ExecNonQuery(string sql)
        {
            lock (_lock)
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        public void Dispose() => _conn.Dispose();
    }
}
