namespace ExampleUnturnedPlugin
{
    internal class StatsEntry
    {
        public string SteamId { get; set; }
        public string Nickname { get; set; }
        public long Kills { get; set; }
        public long Deaths { get; set; }
        public double KillDeathRatio { get; set; }
        public long PlaytimeSeconds { get; set; }
    }
}
