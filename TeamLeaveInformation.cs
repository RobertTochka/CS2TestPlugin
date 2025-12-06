
namespace CS2TestPlugin
{
    internal class TeamLeaveInformation
    {
        public long TeamId { get; set; }

        // реальные SteamId (или псевдо-ключи) и сколько раз они ливали
        public Dictionary<ulong, int> LeavedGuys { get; set; } = new Dictionary<ulong, int>();

        // текущее множество отсутствующих (SteamId или псевдо-ключи)
        public HashSet<ulong> CurrentLeavers { get; set; } = new HashSet<ulong>();

        // сколько ботов мы уже добавили для этой команды
        public int AddedBotsCount { get; set; } = 0;

        public bool RegisterLeave(ulong playerId)
        {
            if (!LeavedGuys.TryGetValue(playerId, out var cnt))
            {
                LeavedGuys[playerId] = 1;
                CurrentLeavers.Add(playerId);
                return true;
            }

            LeavedGuys[playerId] = cnt + 1;
            CurrentLeavers.Add(playerId);
            return false;
        }
        public void MarkReturned(ulong playerId)
        {
            CurrentLeavers.Remove(playerId);
        }

        public bool HasCurrentLeavers() => CurrentLeavers.Count > 0;
    }
}
