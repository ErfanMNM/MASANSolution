using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpT.Logs
{
    public static class LogFlushRegistry
    {
        private static readonly object Sync = new object();
        private static readonly HashSet<Action> Flushers = new HashSet<Action>();

        internal static void Register(Action flush)
        {
            lock (Sync) Flushers.Add(flush);
        }

        internal static void Unregister(Action flush)
        {
            lock (Sync) Flushers.Remove(flush);
        }

        public static void FlushAll()
        {
            Action[] snapshot;
            lock (Sync)
            {
                snapshot = new Action[Flushers.Count];
                Flushers.CopyTo(snapshot);
            }

            var errors = new List<Exception>();
            foreach (var flush in snapshot)
            {
                try { flush(); }
                catch (Exception ex) { errors.Add(ex); }
            }

            if (errors.Count > 0)
                throw new AggregateException("Không thể hoàn tất hàng rào ghi của một hoặc nhiều nhật ký.", errors);
        }
    }

    public class LogEntry<TAction> where TAction : struct, IConvertible
    {
        public int Id { get; set; }
        public string TimeISO { get; set; }
        public long TimestampMs { get; set; }
        public string User { get; set; }
        public string Code { get; set; }
        public TAction Action { get; set; }
        public string Description { get; set; }
        public string JsonParams { get; set; }
    }

    public class LogHelper<TAction> : IDisposable where TAction : struct, IConvertible
    {
        private abstract class QueueItem { }

        private sealed class EntryItem : QueueItem
        {
            public LogEntry<TAction> Entry;
        }

        private sealed class FlushItem : QueueItem
        {
            public readonly TaskCompletionSource<bool> Completion =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private readonly string _dbPath;
        private readonly string _connectionString;
        private readonly BlockingCollection<QueueItem> _logQueue = new BlockingCollection<QueueItem>();
        private readonly Task _logWorker;
        private readonly object _queueSync = new object();
        private bool _disposed;

        public LogHelper(string dbPath)
        {
            if (!typeof(TAction).IsEnum)
                throw new ArgumentException("TAction phải là enum");

            _dbPath = dbPath;
            _connectionString = $"Data Source={_dbPath};Version=3;";
            InitDatabase();

            _logWorker = Task.Factory.StartNew(ProcessLogQueue,
                TaskCreationOptions.LongRunning);
            LogFlushRegistry.Register(Flush);
        }

        private void InitDatabase()
        {
            var directory = Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
            if (!File.Exists(_dbPath))
            {
                SQLiteConnection.CreateFile(_dbPath);
            }

            using (var conn = new SQLiteConnection(_connectionString))
            {
                conn.Open();

                using (var pragmaCmd = conn.CreateCommand())
                {
                    pragmaCmd.CommandText = "PRAGMA journal_mode=WAL;";
                    pragmaCmd.ExecuteNonQuery();
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        CREATE TABLE IF NOT EXISTS Logs (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            TimeISO TEXT,
                            TimestampMs INTEGER,
                            User TEXT,
                            Code TEXT NOT NULL DEFAULT 0,
                            Action TEXT,
                            Description TEXT,
                            JsonParams TEXT
                        );";
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public Task WriteLogAsync(string user, TAction action , string description, string jsonParams = "", string Code = "SE001")
        {
            var now = DateTime.UtcNow;
            var timestampMs = (long)(now - new DateTime(1970, 1, 1)).TotalMilliseconds;
            var timeISO = now.ToString("o");

            var entry = new LogEntry<TAction>
            {
                TimeISO = timeISO,
                TimestampMs = timestampMs,
                User = user,
                Code = Code,
                Action = action,
                Description = description,
                JsonParams = jsonParams ?? ""
            };

            lock (_queueSync)
            {
                if (_logWorker.IsFaulted) _logWorker.GetAwaiter().GetResult();
                _logQueue.Add(new EntryItem { Entry = entry });
            }
            return Task.CompletedTask;
        }

        private void Flush()
        {
            FlushItem barrier = null;
            bool waitForCompletedWorker;
            lock (_queueSync)
            {
                waitForCompletedWorker = _disposed;
                if (!waitForCompletedWorker)
                {
                    if (_logWorker.IsCompleted)
                        _logWorker.GetAwaiter().GetResult();
                    barrier = new FlushItem();
                    _logQueue.Add(barrier);
                }
            }

            if (waitForCompletedWorker)
            {
                _logWorker.GetAwaiter().GetResult();
                return;
            }

            var finished = Task.WhenAny(barrier.Completion.Task, _logWorker).GetAwaiter().GetResult();
            if (!ReferenceEquals(finished, barrier.Completion.Task))
                _logWorker.GetAwaiter().GetResult();
            barrier.Completion.Task.GetAwaiter().GetResult();
        }

        private void ProcessLogQueue()
        {
            using (var conn = new SQLiteConnection(_connectionString))
            {
                conn.Open();
                Exception storageFailure = null;

                foreach (var item in _logQueue.GetConsumingEnumerable())
                {
                    var barrier = item as FlushItem;
                    if (barrier != null)
                    {
                        if (storageFailure == null) barrier.Completion.TrySetResult(true);
                        else barrier.Completion.TrySetException(storageFailure);
                        continue;
                    }

                    var entry = ((EntryItem)item).Entry;
                    try
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.CommandText = @"
                                INSERT INTO Logs (TimeISO, TimestampMs, User, Code, Action, Description, JsonParams)
                                VALUES (@TimeISO, @TimestampMs, @User, @Code, @Action, @Description, @JsonParams);";
                            cmd.Parameters.AddWithValue("@TimeISO", entry.TimeISO);
                            cmd.Parameters.AddWithValue("@TimestampMs", entry.TimestampMs);
                            cmd.Parameters.AddWithValue("@User", entry.User);
                            cmd.Parameters.AddWithValue("@Code", entry.Code);
                            cmd.Parameters.AddWithValue("@Action", entry.Action.ToString());
                            cmd.Parameters.AddWithValue("@Description", entry.Description);
                            cmd.Parameters.AddWithValue("@JsonParams", entry.JsonParams ?? "");
                            cmd.ExecuteNonQuery();
                        }
                    }
                    catch (Exception ex)
                    {
                        try
                        {
                            var fallbackPath = Path.Combine(Path.GetDirectoryName(_dbPath), "fallback_log.txt");
                            var sb = new StringBuilder();
                            sb.AppendLine($"[{DateTime.UtcNow:o}] FAIL TO WRITE LOG");
                            if (entry != null)
                            {
                                sb.AppendLine($"User: {entry.User}");
                                sb.AppendLine($"Code: {entry.Code}");
                                sb.AppendLine($"Action: {entry.Action}");
                                sb.AppendLine($"Description: {entry.Description}");
                                sb.AppendLine($"JsonParams: {entry.JsonParams}");
                            }
                            sb.AppendLine($"Error: {ex}");
                            sb.AppendLine();

                            File.AppendAllText(fallbackPath, sb.ToString(), Encoding.UTF8);
                        }
                        catch (Exception fallbackError)
                        {
                            storageFailure = new AggregateException("Không thể ghi nhật ký vào SQLite và file dự phòng.", ex, fallbackError);
                        }
                    }
                }
                if (storageFailure != null) throw storageFailure;
            }
        }

        public List<LogEntry<TAction>> GetLogs(int limit = 100, int offset = 0)
        {
            var logs = new List<LogEntry<TAction>>();
            using (var conn = new SQLiteConnection(_connectionString))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT * FROM Logs ORDER BY Id DESC LIMIT @Limit OFFSET @Offset;";
                    cmd.Parameters.AddWithValue("@Limit", limit);
                    cmd.Parameters.AddWithValue("@Offset", offset);

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            logs.Add(ReadLogEntry(reader));
                        }
                    }
                }
            }
            return logs;
        }

        public List<LogEntry<TAction>> GetLogsByTime(DateTime from, DateTime to)
        {
            var logs = new List<LogEntry<TAction>>();
            var fromMs = (long)(from.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalMilliseconds;
            var toMs = (long)(to.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalMilliseconds;

            using (var conn = new SQLiteConnection(_connectionString))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT * FROM Logs WHERE TimestampMs BETWEEN @From AND @To ORDER BY Id DESC;";
                    cmd.Parameters.AddWithValue("@From", fromMs);
                    cmd.Parameters.AddWithValue("@To", toMs);

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            logs.Add(ReadLogEntry(reader));
                        }
                    }
                }
            }
            return logs;
        }

        public List<LogEntry<TAction>> GetLogsByAction(TAction action)
        {
            var logs = new List<LogEntry<TAction>>();
            using (var conn = new SQLiteConnection(_connectionString))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT * FROM Logs WHERE Action = @Action ORDER BY Id DESC;";
                    cmd.Parameters.AddWithValue("@Action", action.ToString());

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            logs.Add(ReadLogEntry(reader));
                        }
                    }
                }
            }
            return logs;
        }

        public List<LogEntry<TAction>> GetLogsByUser(string user)
        {
            var logs = new List<LogEntry<TAction>>();
            using (var conn = new SQLiteConnection(_connectionString))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT * FROM Logs WHERE User = @User ORDER BY Id DESC;";
                    cmd.Parameters.AddWithValue("@User", user);

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            logs.Add(ReadLogEntry(reader));
                        }
                    }
                }
            }
            return logs;
        }

        private LogEntry<TAction> ReadLogEntry(SQLiteDataReader reader)
        {
            TAction action = default(TAction);
            try
            {
                action = (TAction)Enum.Parse(typeof(TAction), reader["Action"].ToString());
            }
            catch { /* fallback giữ default */ }

            return new LogEntry<TAction>
            {
                Id = Convert.ToInt32(reader["Id"]),
                TimeISO = reader["TimeISO"].ToString(),
                TimestampMs = Convert.ToInt64(reader["TimestampMs"]),
                User = reader["User"].ToString(),
                Code = reader["Code"].ToString(),
                Action = action,
                Description = reader["Description"].ToString(),
                JsonParams = reader["JsonParams"].ToString()
            };
        }

        public void Dispose()
        {
            lock (_queueSync)
            {
                if (!_disposed)
                {
                    _disposed = true;
                    _logQueue.CompleteAdding();
                }
            }
            try { _logWorker.Wait(); }
            finally { LogFlushRegistry.Unregister(Flush); }
        }
    }
}
