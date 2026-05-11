using Newtonsoft.Json;
using Rocket.Core.Logging;
using SDG.Unturned;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ExampleUnturnedPlugin
{
    internal class Database
    {
        private readonly string filePath;
        private readonly object syncRoot = new object();
        private readonly List<Action<Dictionary<string, PlayerStats>>> pendingUpdates = new List<Action<Dictionary<string, PlayerStats>>>();
        private Dictionary<string, PlayerStats> players = new Dictionary<string, PlayerStats>();
        private Task currentLoadTask = Task.CompletedTask;
        private Task currentSaveTask = Task.CompletedTask;
        private readonly object saveTaskLock = new object();
        private bool isLoaded;
        private bool saveRequestedWhileLoading;

        public Database(string filePath)
        {
            this.filePath = filePath;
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
                Dictionary<string, PlayerStats> loadedPlayers = LoadFromDisk();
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
                    shouldSaveAfterLoad = saveRequestedWhileLoading || !File.Exists(filePath);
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
                        string directory = Path.GetDirectoryName(filePath);
                        if (!string.IsNullOrEmpty(directory))
                        {
                            Directory.CreateDirectory(directory);
                        }

                        string json = JsonConvert.SerializeObject(snapshot, Formatting.Indented);
                        File.WriteAllText(filePath, json);
                    }
                    catch (Exception ex)
                    {
                        Logger.Log(ex);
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
            catch(Exception ex) 
            {
                Logger.Log(ex);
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

        private Dictionary<string, PlayerStats> LoadFromDisk()
        {
            try
            {
                string directory = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                if (!File.Exists(filePath))
                {
                    return new Dictionary<string, PlayerStats>();
                }

                string json = File.ReadAllText(filePath);
                return JsonConvert.DeserializeObject<Dictionary<string, PlayerStats>>(json)
                       ?? new Dictionary<string, PlayerStats>();
            }
            catch
            {
                return new Dictionary<string, PlayerStats>();
            }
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
