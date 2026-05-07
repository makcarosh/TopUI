using Rocket.API;
using Rocket.Core.Logging;
using Rocket.Unturned.Chat;
using Rocket.Unturned.Player;
using System;
using System.Collections.Generic;

namespace ExampleUnturnedPlugin.Commands
{
    public class StatsCommand : IRocketCommand
    {
        public AllowedCaller AllowedCaller => AllowedCaller.Player;

        public string Name => "stats";

        public string Help => "Open server stats";

        public string Syntax => "";

        public List<string> Aliases => new List<string> { "stat", "top" };

        public List<string> Permissions => new List<string> { "stats" };

        public void Execute(IRocketPlayer caller, string[] command)
        {
            UnturnedPlayer player = (UnturnedPlayer)caller;

            try
            {
                if (!Plugin.Instance.Database.IsLoaded)
                {
                    UnturnedChat.Say(player, "Stats are still loading.");
                    return;
                }

                Plugin.Instance.UpdateOnlinePlaytimes();
                YourUI.Open(player, Plugin.Instance.Database.GetStats());
            }
            catch (Exception exception)
            {
                Logger.LogException(exception);
                UnturnedChat.Say(player, "Failed to load stats.");
            }
        }
    }
}
