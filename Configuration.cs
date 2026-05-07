using Rocket.API;

namespace ExampleUnturnedPlugin
{
    public class Configuration : IRocketPluginConfiguration
    {
        public string JsonFileName;
        public string DatabaseFileName;
        public string PlaytimeUnit;
        public ushort EffectId;
        public short EffectKey;
        public bool AutoLoadWorkshopItem;
        public ulong WorkshopFileId;

        public void LoadDefaults()
        {
            JsonFileName = "stats.json";
            DatabaseFileName = "stats.db";
            PlaytimeUnit = "seconds";
            EffectId = 32871;
            EffectKey = 2871;
            AutoLoadWorkshopItem = true;
            WorkshopFileId = 3715765915UL;
        }
    }
}
