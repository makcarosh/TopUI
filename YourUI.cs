using Rocket.Unturned.Player;
using SDG.NetTransport;
using SDG.Unturned;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ExampleUnturnedPlugin
{
    internal class YourUI
    {
        private const int PageSize = 10;
        private static readonly Dictionary<ulong, StatsUiSession> Sessions = new Dictionary<ulong, StatsUiSession>();

        public static void Open(UnturnedPlayer player, List<StatsEntry> entries)
        {
            ulong steamId = player.CSteamID.m_SteamID;
            Sessions[steamId] = new StatsUiSession(entries);

            ITransportConnection connection = GetConnection(player);
            EffectManager.sendUIEffect(EffectId, EffectKey, connection, true);
            Render(player);
        }

        public static void HandleButtonClick(Player player, string buttonName)
        {
            UnturnedPlayer unturnedPlayer = UnturnedPlayer.FromPlayer(player);
            if (unturnedPlayer == null)
            {
                return;
            }

            ulong steamId = unturnedPlayer.CSteamID.m_SteamID;
            StatsUiSession session;
            if (!Sessions.TryGetValue(steamId, out session))
            {
                return;
            }

            switch (buttonName)
            {
                case "Close_Button":
                    Close(unturnedPlayer);
                    return;

                case "Up_Button":
                    session.PreviousPage();
                    Render(unturnedPlayer);
                    return;

                case "Down_Button":
                    session.NextPage();
                    Render(unturnedPlayer);
                    return;

                case "Kills_Button":
                case "Kills":
                    session.ApplySort(StatsSortColumn.Kills);
                    Render(unturnedPlayer);
                    return;

                case "Death_Button":
                case "Death":
                    session.ApplySort(StatsSortColumn.Deaths);
                    Render(unturnedPlayer);
                    return;

                case "Cooldown_Button":
                case "Cooldown":
                    session.ApplySort(StatsSortColumn.KillDeathRatio);
                    Render(unturnedPlayer);
                    return;

                case "Time_Button":
                case "Time":
                    session.ApplySort(StatsSortColumn.Time);
                    Render(unturnedPlayer);
                    return;
            }

            // Handle nickname button clicks like "NickNameButton1", "NickName1" or "Nickname1"
            if (buttonName.StartsWith("NickName", StringComparison.OrdinalIgnoreCase)
                || buttonName.StartsWith("Nickname", StringComparison.OrdinalIgnoreCase))
            {
                string digits = new string(buttonName.Where(char.IsDigit).ToArray());
                if (int.TryParse(digits, out int btnNumber))
                {
                    int index = btnNumber - 1;
                    List<StatsEntry> page = session.GetCurrentPage();
                    if (index >= 0 && index < page.Count)
                    {
                        StatsEntry clicked = page[index];
                        string clickedSteamId = clicked.SteamId;
                        string display = string.IsNullOrEmpty(clicked.Nickname) ? clickedSteamId : clicked.Nickname;
                        OpenSteamProfile(unturnedPlayer, clickedSteamId, display);
                        return;
                    }
                }
            }
        }

        public static void Remove(UnturnedPlayer player)
        {
            if (player != null)
            {
                Sessions.Remove(player.CSteamID.m_SteamID);
            }
        }

        public static void ClearSessions()
        {
            Sessions.Clear();
        }

        private static void Close(UnturnedPlayer player)
        {
            Sessions.Remove(player.CSteamID.m_SteamID);
            EffectManager.askEffectClearByID(EffectId, GetConnection(player));
        }

        private static void OpenSteamProfile(UnturnedPlayer player, string steamId, string display)
        {
            string profileUrl = "https://steamcommunity.com/profiles/" + steamId;
            string message = "\u041e\u0442\u043a\u0440\u044b\u0442\u044c Steam-\u043f\u0440\u043e\u0444\u0438\u043b\u044c " + display + "?";
            player.Player.sendBrowserRequest(message, profileUrl);
        }

        private static void Render(UnturnedPlayer player)
        {
            StatsUiSession session = Sessions[player.CSteamID.m_SteamID];
            ITransportConnection connection = GetConnection(player);
            List<StatsEntry> page = session.GetCurrentPage();
            int offset = session.Page * PageSize;

            for (int i = 0; i < PageSize; i++)
            {
                int row = i + 1;
                if (i >= page.Count)
                {
                    SetRow(connection, row, "", "", "", "", "", "");
                    continue;
                }

                StatsEntry entry = page[i];
                SetRow(
                    connection,
                    row,
                    (offset + row).ToString(CultureInfo.InvariantCulture),
                    string.IsNullOrEmpty(entry.Nickname) ? entry.SteamId : entry.Nickname,
                    entry.Kills.ToString(CultureInfo.InvariantCulture),
                    entry.Deaths.ToString(CultureInfo.InvariantCulture),
                    entry.KillDeathRatio.ToString("0.##", CultureInfo.InvariantCulture),
                    FormatHours(entry.PlaytimeSeconds));
            }
        }

        private static void SetRow(
            ITransportConnection connection,
            int row,
            string top,
            string nickname,
            string kills,
            string deaths,
            string killDeathRatio,
            string time)
        {
            EffectManager.sendUIEffectText(EffectKey, connection, true, "Num" + row, top);
            EffectManager.sendUIEffectText(EffectKey, connection, true, "NickName" + row, nickname);
            EffectManager.sendUIEffectText(EffectKey, connection, true, "Kill" + row, kills);
            EffectManager.sendUIEffectText(EffectKey, connection, true, "Death" + row, deaths);
            EffectManager.sendUIEffectText(EffectKey, connection, true, "Cooldown" + row, killDeathRatio);
            EffectManager.sendUIEffectText(EffectKey, connection, true, "Time" + row, time);
        }

        private static string FormatHours(long playtimeSeconds)
        {
            long hours = (long)Math.Floor(playtimeSeconds / 3600d);
            return hours.ToString(CultureInfo.InvariantCulture) + "\u0427";
        }

        private static ITransportConnection GetConnection(UnturnedPlayer player)
        {
            return player.Player.channel.owner.transportConnection;
        }

        private static ushort EffectId
        {
            get { return Plugin.Instance == null ? (ushort)32871 : Plugin.Instance.Configuration.Instance.EffectId; }
        }

        private static short EffectKey
        {
            get { return Plugin.Instance == null ? (short)2871 : Plugin.Instance.Configuration.Instance.EffectKey; }
        }

        private class StatsUiSession
        {
            private readonly List<StatsEntry> entries;
            private StatsSortColumn sortColumn;
            private bool sortDescending;
            private bool sortButtonWasClicked;

            public StatsUiSession(List<StatsEntry> entries)
            {
                this.entries = entries ?? new List<StatsEntry>();
                sortColumn = StatsSortColumn.Kills;
                sortDescending = true;
                sortButtonWasClicked = false;
                Page = 0;
            }

            public int Page { get; private set; }

            public void ApplySort(StatsSortColumn column)
            {
                if (sortColumn == column && sortButtonWasClicked)
                {
                    sortDescending = !sortDescending;
                }
                else
                {
                    sortColumn = column;
                    sortDescending = true;
                }

                sortButtonWasClicked = true;
                Page = 0;
            }

            public void PreviousPage()
            {
                if (Page > 0)
                {
                    Page--;
                }
            }

            public void NextPage()
            {
                if (Page < MaxPage)
                {
                    Page++;
                }
            }

            public List<StatsEntry> GetCurrentPage()
            {
                return GetSortedEntries()
                    .Skip(Page * PageSize)
                    .Take(PageSize)
                    .ToList();
            }

            private int MaxPage
            {
                get
                {
                    if (entries.Count == 0)
                    {
                        return 0;
                    }

                    return (entries.Count - 1) / PageSize;
                }
            }

            private IEnumerable<StatsEntry> GetSortedEntries()
            {
                Func<StatsEntry, object> selector;

                switch (sortColumn)
                {
                    case StatsSortColumn.Deaths:
                        selector = entry => entry.Deaths;
                        break;

                    case StatsSortColumn.KillDeathRatio:
                        selector = entry => entry.KillDeathRatio;
                        break;

                    case StatsSortColumn.Time:
                        selector = entry => entry.PlaytimeSeconds;
                        break;

                    default:
                        selector = entry => entry.Kills;
                        break;
                }

                IOrderedEnumerable<StatsEntry> sorted = sortDescending
                    ? entries.OrderByDescending(selector)
                    : entries.OrderBy(selector);

                return sorted.ThenBy(entry => entry.Nickname);
            }
        }
    }
}
