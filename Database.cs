using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ExampleUnturnedPlugin
{
    internal class Database
    {
        private readonly string filePath;
        private readonly string legacyJsonPath;
        private readonly object syncRoot = new object();
        private readonly List<Action<Dictionary<string, PlayerStats>>> pendingUpdates = new List<Action<Dictionary<string, PlayerStats>>>();
        private readonly object saveTaskLock = new object();
        private Dictionary<string, PlayerStats> players = new Dictionary<string, PlayerStats>();
        private Task currentLoadTask = Task.CompletedTask;
        private Task currentSaveTask = Task.CompletedTask;
        private bool isLoaded;
        private bool saveRequestedWhileLoading;

        public Database(string filePath, string legacyJsonPath)
        {
            this.filePath = filePath;
            this.legacyJsonPath = legacyJsonPath;
        }

        public bool IsLoaded
        {
            get
            {
                lock (syncRoot)
                {
                    return isLoaded;
                }
            }
        }

        public void Load()
        {
            currentLoadTask = Task.Run(() =>
            {
                Dictionary<string, PlayerStats> loadedPlayers;
                try
                {
                    loadedPlayers = LoadFromDatabase();
                }
                catch
                {
                    loadedPlayers = new Dictionary<string, PlayerStats>();
                }

                bool shouldSaveAfterLoad;

                lock (syncRoot)
                {
                    players = loadedPlayers;

                    foreach (Action<Dictionary<string, PlayerStats>> pendingUpdate in pendingUpdates)
                    {
                        pendingUpdate(players);
                    }

                    pendingUpdates.Clear();
                    isLoaded = true;
                    shouldSaveAfterLoad = saveRequestedWhileLoading;
                    saveRequestedWhileLoading = false;
                }

                if (shouldSaveAfterLoad)
                {
                    Save();
                }
            });
        }

        public void Save()
        {
            Dictionary<string, PlayerStats> snapshot;
            lock (syncRoot)
            {
                if (!isLoaded)
                {
                    saveRequestedWhileLoading = true;
                    return;
                }

                snapshot = ClonePlayers(players);
            }

            lock (saveTaskLock)
            {
                currentSaveTask = currentSaveTask.ContinueWith(_ =>
                {
                    try
                    {
                        SaveSnapshotToDatabase(snapshot);
                    }
                    catch
                    {
                        // Keep the save queue alive even if SQLite throws.
                    }
                }, TaskScheduler.Default);
            }
        }

        public void Flush()
        {
            Task loadTask = currentLoadTask;

            try
            {
                loadTask?.Wait();

                Task saveTask;
                lock (saveTaskLock)
                {
                    saveTask = currentSaveTask;
                }

                saveTask?.Wait();
            }
            catch
            {
                // ignore
            }
        }

        public void UpdatePlayer(ulong steamId, string nickname)
        {
            UpdateStats(stats =>
            {
                PlayerStats playerStats = GetOrCreate(stats, steamId);
                if (!string.IsNullOrWhiteSpace(nickname))
                {
                    playerStats.Nickname = nickname;
                }
            });
        }

        public void AddKill(ulong steamId, string nickname)
        {
            UpdateStats(stats =>
            {
                PlayerStats playerStats = GetOrCreate(stats, steamId);
                playerStats.Kills++;

                if (!string.IsNullOrWhiteSpace(nickname))
                {
                    playerStats.Nickname = nickname;
                }
            });
        }

        public void AddDeath(ulong steamId, string nickname)
        {
            UpdateStats(stats =>
            {
                PlayerStats playerStats = GetOrCreate(stats, steamId);
                playerStats.Deaths++;

                if (!string.IsNullOrWhiteSpace(nickname))
                {
                    playerStats.Nickname = nickname;
                }
            });
        }

        public void AddPlaytime(ulong steamId, string nickname, long seconds)
        {
            if (seconds <= 0)
            {
                return;
            }

            UpdateStats(stats =>
            {
                PlayerStats playerStats = GetOrCreate(stats, steamId);
                playerStats.PlaytimeSeconds += seconds;

                if (!string.IsNullOrWhiteSpace(nickname))
                {
                    playerStats.Nickname = nickname;
                }
            });
        }

        public List<StatsEntry> GetStats()
        {
            lock (syncRoot)
            {
                return players
                    .Select(pair => new StatsEntry
                    {
                        SteamId = pair.Key,
                        Nickname = pair.Value.Nickname,
                        Kills = pair.Value.Kills,
                        Deaths = pair.Value.Deaths,
                        KillDeathRatio = CalculateKillDeathRatio(pair.Value.Kills, pair.Value.Deaths),
                        PlaytimeSeconds = pair.Value.PlaytimeSeconds
                    })
                    .OrderByDescending(entry => entry.Kills)
                    .ThenBy(entry => entry.Nickname)
                    .ToList();
            }
        }

        private void UpdateStats(Action<Dictionary<string, PlayerStats>> update)
        {
            lock (syncRoot)
            {
                if (isLoaded)
                {
                    update(players);
                }
                else
                {
                    pendingUpdates.Add(update);
                }
            }
        }

        private Dictionary<string, PlayerStats> LoadFromDatabase()
        {
            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            bool shouldMigrateJson = !File.Exists(filePath)
                && !string.IsNullOrEmpty(legacyJsonPath)
                && File.Exists(legacyJsonPath);

            using (SQLiteConnection connection = OpenConnection())
            {
                EnsureSchema(connection);

                if (shouldMigrateJson)
                {
                    Dictionary<string, PlayerStats> legacyPlayers = LoadLegacyJson();
                    if (legacyPlayers.Count > 0)
                    {
                        SaveSnapshot(connection, legacyPlayers);
                        return legacyPlayers;
                    }
                }

                return ReadPlayers(connection);
            }
        }

        private void SaveSnapshotToDatabase(Dictionary<string, PlayerStats> snapshot)
        {
            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using (SQLiteConnection connection = OpenConnection())
            {
                EnsureSchema(connection);
                SaveSnapshot(connection, snapshot);
            }
        }

        private SQLiteConnection OpenConnection()
        {
            SQLiteConnectionStringBuilder builder = new SQLiteConnectionStringBuilder
            {
                DataSource = filePath,
                Version = 3,
                FailIfMissing = false
            };

            SQLiteConnection connection = new SQLiteConnection(builder.ToString());
            connection.Open();

            ExecuteNonQuery(connection, "PRAGMA journal_mode=WAL;");
            ExecuteNonQuery(connection, "PRAGMA synchronous=NORMAL;");

            return connection;
        }

        private static void EnsureSchema(SQLiteConnection connection)
        {
            ExecuteNonQuery(connection,
                "CREATE TABLE IF NOT EXISTS player_stats (" +
                "steam_id TEXT PRIMARY KEY NOT NULL, " +
                "nickname TEXT NULL, " +
                "kills INTEGER NOT NULL DEFAULT 0, " +
                "deaths INTEGER NOT NULL DEFAULT 0, " +
                "playtime_seconds INTEGER NOT NULL DEFAULT 0" +
                ");");
        }

        private static Dictionary<string, PlayerStats> ReadPlayers(SQLiteConnection connection)
        {
            Dictionary<string, PlayerStats> result = new Dictionary<string, PlayerStats>();

            using (SQLiteCommand command = connection.CreateCommand())
            {
                command.CommandText = "SELECT steam_id, nickname, kills, deaths, playtime_seconds FROM player_stats;";

                using (SQLiteDataReader reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        string steamId = Convert.ToString(reader["steam_id"]);
                        if (string.IsNullOrEmpty(steamId))
                        {
                            continue;
                        }

                        result[steamId] = new PlayerStats
                        {
                            Nickname = reader["nickname"] == DBNull.Value ? null : Convert.ToString(reader["nickname"]),
                            Kills = Convert.ToInt64(reader["kills"]),
                            Deaths = Convert.ToInt64(reader["deaths"]),
                            PlaytimeSeconds = Convert.ToInt64(reader["playtime_seconds"])
                        };
                    }
                }
            }

            return result;
        }

        private static void SaveSnapshot(SQLiteConnection connection, Dictionary<string, PlayerStats> snapshot)
        {
            using (SQLiteTransaction transaction = connection.BeginTransaction())
            using (SQLiteCommand deleteCommand = connection.CreateCommand())
            using (SQLiteCommand insertCommand = connection.CreateCommand())
            {
                deleteCommand.Transaction = transaction;
                deleteCommand.CommandText = "DELETE FROM player_stats;";
                deleteCommand.ExecuteNonQuery();

                insertCommand.Transaction = transaction;
                insertCommand.CommandText =
                    "INSERT INTO player_stats (steam_id, nickname, kills, deaths, playtime_seconds) " +
                    "VALUES (@steam_id, @nickname, @kills, @deaths, @playtime_seconds);";
                insertCommand.Parameters.Add("@steam_id", DbType.String);
                insertCommand.Parameters.Add("@nickname", DbType.String);
                insertCommand.Parameters.Add("@kills", DbType.Int64);
                insertCommand.Parameters.Add("@deaths", DbType.Int64);
                insertCommand.Parameters.Add("@playtime_seconds", DbType.Int64);

                foreach (KeyValuePair<string, PlayerStats> pair in snapshot)
                {
                    insertCommand.Parameters["@steam_id"].Value = pair.Key;
                    insertCommand.Parameters["@nickname"].Value = string.IsNullOrWhiteSpace(pair.Value.Nickname)
                        ? (object)DBNull.Value
                        : pair.Value.Nickname;
                    insertCommand.Parameters["@kills"].Value = pair.Value.Kills;
                    insertCommand.Parameters["@deaths"].Value = pair.Value.Deaths;
                    insertCommand.Parameters["@playtime_seconds"].Value = pair.Value.PlaytimeSeconds;
                    insertCommand.ExecuteNonQuery();
                }

                transaction.Commit();
            }
        }

        private Dictionary<string, PlayerStats> LoadLegacyJson()
        {
            try
            {
                string json = File.ReadAllText(legacyJsonPath);
                return JsonConvert.DeserializeObject<Dictionary<string, PlayerStats>>(json)
                       ?? new Dictionary<string, PlayerStats>();
            }
            catch
            {
                return new Dictionary<string, PlayerStats>();
            }
        }

        private static void ExecuteNonQuery(SQLiteConnection connection, string sql)
        {
            using (SQLiteCommand command = connection.CreateCommand())
            {
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }

        private static PlayerStats GetOrCreate(Dictionary<string, PlayerStats> statsByPlayer, ulong steamId)
        {
            string key = steamId.ToString();
            PlayerStats stats;
            if (!statsByPlayer.TryGetValue(key, out stats))
            {
                stats = new PlayerStats();
                statsByPlayer[key] = stats;
            }

            return stats;
        }

        private static double CalculateKillDeathRatio(long kills, long deaths)
        {
            if (deaths <= 0)
            {
                return kills;
            }

            return (double)kills / deaths;
        }

        private static Dictionary<string, PlayerStats> ClonePlayers(Dictionary<string, PlayerStats> source)
        {
            return source.ToDictionary(
                pair => pair.Key,
                pair => new PlayerStats
                {
                    Nickname = pair.Value.Nickname,
                    Kills = pair.Value.Kills,
                    Deaths = pair.Value.Deaths,
                    PlaytimeSeconds = pair.Value.PlaytimeSeconds
                });
        }
    }

    internal class PlayerStats
    {
        [JsonProperty("nickname")]
        public string Nickname { get; set; }

        [JsonProperty("kills")]
        public long Kills { get; set; }

        [JsonProperty("deaths")]
        public long Deaths { get; set; }

        [JsonProperty("playtime")]
        public long PlaytimeSeconds { get; set; }
    }
}
