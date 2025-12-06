using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;

namespace CS2TestPlugin
{
    public enum State { Warmup, Knife, Playing};
    public class GameHandler
    {
        private static readonly string Production = "Production";
        private static readonly string Local = "LOCAL";
        private readonly ILogger<GameHandler> _logger;
        private readonly ServerSource _serverSrc;
        private long[] ct_team = [];
        private long[] t_team = [];
        public ulong LastPicker { get; private set; } = 0;
        public bool LiveLaunched { get; set; }
        private Dictionary<long, CsTeam> _playerTeams = new();

        public void SetLastMapPickTeamWinner(byte teamWinner)
        {
            var teamWinnerArray = teamWinner == (byte)CsTeam.Terrorist ? t_team : ct_team;
            var participiantId = teamWinnerArray[0];
            LastPicker = (ulong)Configuration!.Teams.
                First(t => t.SteamIds.Contains((long)participiantId))
                .CreatorSteamId;
        }
        public bool ApplyKnifeRoundResults => LastPicker.Equals(0);
        public bool TeamSwitched { get; set; }
        private string? Stage => Production;
        public State State { get; set; } = State.Warmup;
        public bool ShouldIStartKnifeRound()
        {
            return Configuration!.PlayingMaps.Select(a => a.Map).Last().Equals(CurrentMap);
        }
        public List<long> ResolvedSteamIds => Configuration == null ? new() 
            : Configuration.Teams.SelectMany(t => t.SteamIds)
            .ToList()
            .AddRangeWithReturn(Configuration.AdminsId);
        public void SwitchTeams()
        {
            var tmp = t_team;
            t_team = ct_team;
            ct_team = tmp;

            UpdatePlayerTeams();
            _logger.LogInformation("Команды:");
            _logger.LogInformation(_playerTeams.ToList()[0].ToString());
            _logger.LogInformation(_playerTeams.ToList()[1].ToString());
            Console.WriteLine(_playerTeams.ToList());
        }
        public long GetPlayerForSideApplying()
        {
            if (CurrentMap.Equals(Configuration!.PlayingMaps.Last().Map))
                return (long)LastPicker;
            var opponentTeamId = Configuration!.PlayingMaps.First(c => c.Map.Equals(CurrentMap)).TeamId;
            return Configuration!.Teams.First(t => !t.Id.Equals(opponentTeamId)).CreatorSteamId;
        }
        public InitialConfiguration? Configuration { get; private set; }
        public string CurrentMap { get; set; } = null!;
      
        public bool Initialized { get; set; } = false;
        public GameHandler(ILogger<GameHandler> logger, ServerSource serverSrc)
        {
            _logger = logger;
            _serverSrc = serverSrc;
        }
        public long GetTeamIdByPlayerId(ulong steamId)
        {
            if(Configuration is null)
                return default(long);
            return Configuration.Teams
                .Where(t => t.SteamIds.Contains((long)steamId))
                .First()
                .Id;
        }
        public int PlayersAmount => Configuration == null ? -1 : (int)Configuration.PlayersAmount * 2;
        public async Task GameCanceled(List<long> steamIds)
        {
            if (Configuration is null)
                return;
            var notConnected = Configuration.Teams
                .SelectMany(t => t.SteamIds).Except(steamIds);
            await Task.Delay(500);
        }

        public void UpdatePlayerTeams()
        {
            var dict = new Dictionary<long, CsTeam>();

            if (ct_team != null)
            {
                foreach (var id in ct_team)
                    dict[id] = CsTeam.CounterTerrorist;
            }

            if (t_team != null)
            {
                foreach (var id in t_team)
                    dict[id] = CsTeam.Terrorist;
            }

            if (Configuration?.AdminsId != null)
            {
                foreach (var admin in Configuration.AdminsId)
                    if (!dict.ContainsKey(admin))
                        dict[admin] = CsTeam.Spectator;
            }

            _playerTeams = dict;
        }
        public CsTeam GetTeamForReconnect(long steamId)
        {
            if (Configuration != null
                && Configuration.AdminsId.Contains(steamId)
                && !Configuration.Teams.SelectMany(s => s.SteamIds).Contains(steamId))
                return CsTeam.Spectator;

            if (_playerTeams.TryGetValue(steamId, out var team))
                return team;

            if (ct_team != null && ct_team.Contains(steamId))
                return CsTeam.CounterTerrorist;
            if (t_team != null && t_team.Contains(steamId))
                return CsTeam.Terrorist;

            return CsTeam.Spectator;
        }

        
       private async Task<InitialConfiguration> InitCfgInLocal()
        {
            await Task.Delay(500);
            ServerConfig serverConfig = new ServerConfig
            {
                FriendlyFire = false,
                FreezeTime = 2
            };

            TeamInformation team1 = new TeamInformation
            {
                Id = 1,
                CreatorSteamId = 76561199017417017,
                SteamIds = new List<long> { 76561199017417017 }
            };

            TeamInformation team2 = new TeamInformation
            {
                Id = 2,
                CreatorSteamId = 76561198996833601,
                SteamIds = new List<long> { 76561198996833601 }
            };


            InitialConfiguration initialConfig = new InitialConfiguration
            {
                Id = 12345,
                PlayersAmount = Type.v1,
                Cfg = serverConfig,
                PlayingMaps = new List<MapInformation>
                {
                    new MapInformation { TeamId = 1, IsPicked = true, Map = "de_ancient" },
                    new MapInformation { TeamId = 2, IsPicked = true, Map = "de_inferno" },
                    new MapInformation { TeamId = 1, IsPicked = true, Map = "de_mirage" }
                },
                Teams = new List<TeamInformation> { team1, team2 },
                EdgeConnectTimeOnFirstMap = DateTime.UtcNow.AddSeconds(240),
                WaitToStartTime = TimeSpan.FromSeconds(240),
                StopServerTime = TimeSpan.FromSeconds(40)
            };
            return initialConfig;
        }
        public async Task<bool> LoadInitConfig(int port)
        {
            if (Initialized)
                return Initialized;
            InitialConfiguration? config = null;
            if (Stage == Production)
            {
                config = await _serverSrc.GetConfigWithRetry(port);
            }
            else
            {
                config = await InitCfgInLocal();
            }
            Configuration = config;
            CurrentMap = Configuration!.PlayingMaps.First().Map;
            MapChanged(CurrentMap);
            UpdatePlayerTeams();
            Initialized = true;
            return false;
        }
        public string StartMap => Configuration?.PlayingMaps?.First().Map ?? string.Empty;
        public string LastMap => Configuration?.PlayingMaps?.Last().Map ?? string.Empty;
        private void MapChanged(string mapName)
        {
            var pickedTeamId = Configuration!.PlayingMaps.First(m => m.Map.Equals(mapName)).TeamId;
            t_team = Configuration!.Teams.First(t => t.Id.Equals(pickedTeamId)).SteamIds.ToArray();
            ct_team = Configuration!.Teams.First(t => !t.Id.Equals(pickedTeamId)).SteamIds.ToArray();

            UpdatePlayerTeams();
            
            TeamSwitched = false;
            LiveLaunched = false;
            Configuration.EdgeConnectTimeOnFirstMap = DateTime.UtcNow + Configuration.WaitToStartTime;
        }
        public void ForceWinForTeam(long teamId)
        {
            _ = _serverSrc.NotifyAboutForceWinWithRetry(Configuration?.Id ?? 0, teamId);
        }
        public void GoToNext()
        {

            _logger.LogInformation("Начинаю попытку уведомить сервер о смене карты");
            if (Stage == Production)
            {
                _ = _serverSrc.NotifyAboutMapEndWithRetry(Configuration?.Id ?? 0)
                    .ContinueWith(t =>
                    {
                        if (Configuration != null && t.IsCompletedSuccessfully)
                        {
                            var index = Configuration!.PlayingMaps.FindIndex(s => s.Map.Equals(CurrentMap));
                            if (index != Configuration!.PlayingMaps.Count - 1)
                            {
                                CurrentMap = Configuration!.PlayingMaps[index + 1].Map;
                                MapChanged(CurrentMap);
                            }
                            Configuration.EdgeConnectTimeOnFirstMap = t.Result.EndOfWarmup;
                            _logger.LogInformation("Сервер уведомлен о смене карты");
                        }
                        else
                            _logger.LogError($"Возникла ошибка при попытке уведомить сервер о смене карты");
                    });
            }
            else
            {
                Configuration!.EdgeConnectTimeOnFirstMap = DateTime.UtcNow + TimeSpan.FromSeconds(100);
            }
        }
        public async Task CancelMatch()
        {
            _logger.LogInformation("Начинаю попытку отменить матч");
            try
            {
                if (Stage == Production)
                    await _serverSrc.NotifyAboutLobbyCancelationWithRetry(Configuration?.Id ?? 0);
                else
                    await Task.Delay(1000);
                _logger.LogInformation("Матч был успешно отменен");
            }
            catch(Exception ex)
            {
                _logger.LogError($"Попытка отмены матча провалилась\n{ex.Message}");
            }
        }
        public async Task StartMatch()
        {
            _logger.LogInformation($"Начинаю попытку уведомить сервер о конце разминки и начале основного" +
                $" времени на карте {CurrentMap}");
            try
            {
                if (Stage == Production)
                    await _serverSrc.NotifyAboutAllConnectedWithRetry(Configuration?.Id ?? 0);
                else
                    await Task.Delay(1000);
                _logger.LogInformation($"Попытка уведомить сервер о начале игры на карте {CurrentMap} закончилась УСПЕХОМ");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Попытка уведомить сервер о начале игры на карте {CurrentMap} закончилась Ошибкой\n" +
                    $"{ex.Message}");
            }
        }
        public CsTeam DefineTeamForPlayer(long steamId)
        {
            if (Configuration is null)
                return default;
            return GetTeamForReconnect(steamId);
        }
    }
}
