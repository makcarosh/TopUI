using Rocket.API.Collections;
using Rocket.Core.Logging;
using Rocket.Core.Plugins;
using Rocket.Unturned;
using Rocket.Unturned.Events;
using Rocket.Unturned.Player;
using SDG.Unturned;
using Steamworks;
using System;
using System.Collections.Generic;
using System.IO;

namespace ExampleUnturnedPlugin
{
    public class Plugin : RocketPlugin<Configuration>
    {
        public static Plugin Instance;
        internal Database Database { get; private set; }

        private readonly Dictionary<ulong, DateTime> joinTimes = new Dictionary<ulong, DateTime>();

        protected override void Load()
        {
            Instance = this;

            string databaseFileName = string.IsNullOrWhiteSpace(Configuration.Instance.DatabaseFileName)
                ? Path.ChangeExtension(Configuration.Instance.JsonFileName, ".db")
                : Configuration.Instance.DatabaseFileName;
            string databasePath = Path.Combine(Directory, databaseFileName);
            string legacyJsonPath = Path.Combine(Directory, Configuration.Instance.JsonFileName);
            Database = new Database(databasePath, legacyJsonPath);
            Database.Load();
            EnsureWorkshopItemLoaded();

            U.Events.OnPlayerConnected += Events_OnPlayerConnected;
            U.Events.OnPlayerDisconnected += Events_OnPlayerDisconnected;
            UnturnedPlayerEvents.OnPlayerDeath += Events_OnPlayerDeath;
            EffectManager.onEffectButtonClicked += Events_OnEffectButtonClicked;

            Logger.Log("MyStats loaded.");
        }

        protected override void Unload()
        {
            foreach (SteamPlayer steamPlayer in Provider.clients)
            {
                SavePlaytime(UnturnedPlayer.FromSteamPlayer(steamPlayer));
            }

            U.Events.OnPlayerConnected -= Events_OnPlayerConnected;
            U.Events.OnPlayerDisconnected -= Events_OnPlayerDisconnected;
            UnturnedPlayerEvents.OnPlayerDeath -= Events_OnPlayerDeath;
            EffectManager.onEffectButtonClicked -= Events_OnEffectButtonClicked;

            if (Database != null)
            {
                Database.Save();
                Database.Flush();
            }

            YourUI.ClearSessions();
            joinTimes.Clear();
            Instance = null;

            Logger.Log("MyStats unloaded.");
        }

        private void Events_OnPlayerConnected(UnturnedPlayer player)
        {
            ulong steamId = player.CSteamID.m_SteamID;
            joinTimes[steamId] = DateTime.UtcNow;
            Database.UpdatePlayer(steamId, player.DisplayName);
        }

        private void Events_OnPlayerDisconnected(UnturnedPlayer player)
        {
            SavePlaytime(player);
            YourUI.Remove(player);
            Database.Save();
        }

        internal void UpdateOnlinePlaytimes()
        {
            foreach (SteamPlayer steamPlayer in Provider.clients)
            {
                SavePlaytime(UnturnedPlayer.FromSteamPlayer(steamPlayer), true);
            }

            Database.Save();
        }

        private void Events_OnPlayerDeath(UnturnedPlayer player, EDeathCause cause, ELimb limb, CSteamID murderer)
        {
            if (player != null)
            {
                Database.AddDeath(player.CSteamID.m_SteamID, player.DisplayName);
            }

            if (murderer.m_SteamID != 0 && (player == null || murderer.m_SteamID != player.CSteamID.m_SteamID))
            {
                UnturnedPlayer killer = UnturnedPlayer.FromCSteamID(murderer);
                Database.AddKill(murderer.m_SteamID, killer == null ? null : killer.DisplayName);
            }

            Database.Save();
        }

        private void Events_OnEffectButtonClicked(Player player, string buttonName)
        {
            YourUI.HandleButtonClick(player, buttonName);
        }

        private void EnsureWorkshopItemLoaded()
        {
            if (!Configuration.Instance.AutoLoadWorkshopItem || Configuration.Instance.WorkshopFileId == 0)
            {
                return;
            }

            try
            {
                WorkshopDownloadConfig workshopConfig = WorkshopDownloadConfig.getOrLoad();
                if (workshopConfig.File_IDs == null)
                {
                    workshopConfig.File_IDs = new List<ulong>();
                }

                if (!workshopConfig.File_IDs.Contains(Configuration.Instance.WorkshopFileId))
                {
                    workshopConfig.File_IDs.Add(Configuration.Instance.WorkshopFileId);
                    Logger.Log("Added workshop item " + Configuration.Instance.WorkshopFileId + " to server download list.");
                }

                DedicatedUGC.beginInstallingItems(workshopConfig.Use_Cached_Downloads);
            }
            catch (Exception exception)
            {
                Logger.LogException(exception);
                Logger.LogWarning("Failed to auto-load workshop item " + Configuration.Instance.WorkshopFileId + ".");
            }
        }

        private void SavePlaytime(UnturnedPlayer player)
        {
            SavePlaytime(player, false);
        }

        private void SavePlaytime(UnturnedPlayer player, bool keepTracking)
        {
            if (player == null)
            {
                return;
            }

            ulong steamId = player.CSteamID.m_SteamID;
            DateTime joined;
            if (!joinTimes.TryGetValue(steamId, out joined))
            {
                return;
            }

            long seconds = (long)Math.Floor((DateTime.UtcNow - joined).TotalSeconds);
            if (keepTracking)
            {
                joinTimes[steamId] = DateTime.UtcNow;
            }
            else
            {
                joinTimes.Remove(steamId);
            }

            Database.AddPlaytime(steamId, player.DisplayName, seconds);
        }
    }
}
