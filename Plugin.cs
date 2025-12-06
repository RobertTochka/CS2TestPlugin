using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Utils;
using CS2TestPlugin;
using Microsoft.Extensions.Logging;

public class ManagingPlugin : BasePlugin
{
    private DateTime _timeOfStartTeamChoosing = DateTime.MinValue;
    private TimeSpan _defaultTimeSpanAboutNotification = TimeSpan.FromSeconds(13);
    private TimeSpan _timeToReadInfoAboutNextMap = TimeSpan.FromSeconds(30);
    private bool _firstWarmup = true;
    private bool _appliedFirstWarmup = false;
    private TimeSpan _timeToSwitchOnNextMap = TimeSpan.FromSeconds(16);
    private DateTime _timeToSwitchMap = DateTime.MinValue;
    private TimeSpan _delayToWaitBeforeStartingSideApplying = TimeSpan.FromSeconds(3);
    private DateTime _timeOfLastPlayerConnect = DateTime.MaxValue;
    private TimeSpan _availableTimeForLeave = TimeSpan.FromMinutes(3);
    private int _availableTimeCountToLeave = 6;
    private DateTime _timeOfLastNotifyAboutConnect = DateTime.UtcNow;
    private DateTime _startOfKnifeRound = DateTime.MinValue;
    private TimeSpan _frequencyOfNotifyConnectTime = TimeSpan.FromSeconds(20);
    private readonly GameHandler _handler;
    private List<ulong>? steamIdToShow = null;
    private readonly ILogger<ManagingPlugin> _logger;
    private static readonly string _hostport = "hostport";
    private static DateTime _showNotificationAboutNextMapTime = DateTime.MinValue;
    private static DateTime _timeToClearServerFromPlayerToPrepare = DateTime.MinValue;
    #region TIMEOUT
    private static TimeSpan _timeoutExpiration = TimeSpan.FromSeconds(40);
    private static DateTime _timeOfEndTimeout = DateTime.MinValue;
    private static List<TeamLeaveInformation> _teamsWhichParticipantLeaves = new();
    #endregion
    public bool _switched = false;
    private bool _canceled = false;
    private DateTime _lastNotifyAboutCancel = DateTime.UtcNow;
    private TimeSpan _cancellationNotifyFrequency = TimeSpan.FromMinutes(2);
    private bool _mapPrepare = false;
    private bool _recordingStarted = false;
    private bool _isMapChangedForApplyingTvEnable = false;
    private bool _needToSwitchStartMap = true;
    private int _roundsPlayed = 0;
    private bool _isPaused = false;
    private bool _knifeInProgress = false;
    private volatile int _botAdjustFlag = 0;
    private bool _firstTick = true;
    private bool _needPause = false;
    public ManagingPlugin(GameHandler handler, ILogger<ManagingPlugin> logger)
    {
        _handler = handler;
        _logger = logger;
    }

    #region Общая информация о плагине
    public override string ModuleVersion => "0.0.1";
    public override string ModuleName => "Managin plugin";
    #endregion
    private void KickPlayer(int? userId)
    {
        Logger.LogInformation($"Выгнаг игрок: {userId}");
        Server.ExecuteCommand($"kickid {userId}");
    }
    private string GetTextHtml(string title, string content, string? titleColor = null, string? textColor = null)
    {
        var preferredTextColor = textColor ?? "#e1e817";
        var preferredTitleColor = titleColor ?? "#17e81b";
        return $"<pre>" +
        $"<font color='{preferredTitleColor}'>{title}</font>" +
        $"<br>" +
        $"<font color='{preferredTextColor}'>{content}</font>" +
        $"</pre>";
    }
    private int AmountOfPlayer => PlayersCount;
    private void OnNextMap()
    {
        _switched = true;
        _handler.GoToNext();
    }

    private bool _initializationInProgress = false;
    private async Task<bool> InitServer()
    {
        if (_initializationInProgress)
            return false;

        _initializationInProgress = true;

        Logger.LogInformation("Инициализация сервера");
        var port = ConVar.Find(_hostport);
        var hostPortValue = port!.GetPrimitiveValue<int>();
        var wasInitialized = await _handler.LoadInitConfig(hostPortValue);
        Logger.LogInformation("Инициализация сервера завершена");
        _initializationInProgress = false;

        return wasInitialized;
    }
    private void OnTeamChoosed(bool switched)
    {
        _handler.TeamSwitched = true;
        steamIdToShow = null;
        if (switched)
            TeamSwitch();
        StartLiveMatch();
        _timeOfStartTeamChoosing = DateTime.MinValue;
    }
    private HookResult OnMapEnd(EventCsWinPanelMatch @event, GameEventInfo info)
    {
        _mapPrepare = true;
        _recordingStarted = false;
        _timeToSwitchMap = DateTime.UtcNow + _timeToSwitchOnNextMap;
        _showNotificationAboutNextMapTime = DateTime.UtcNow + _defaultTimeSpanAboutNotification;
        _timeToClearServerFromPlayerToPrepare = DateTime.UtcNow +
            _handler.Configuration!.StopServerTime - TimeSpan.FromSeconds(5);

        if (Server.MapName.Equals(_handler.LastMap))
        {
            _mapPrepare = true;
            return HookResult.Continue;
        }

        Server.PrintToChatAll($"{ChatColors.Green}{"------>"}{ChatColors.White}{"Игра окончена"}{ChatColors.Green}{"<------"}");
        Server.PrintToChatAll("Сейчас произойдет кик игроков с сервера для их подготовки.");
        Server.PrintToChatAll($"Время разминки  {ChatColors.Green}{(int)_handler.Configuration!.WaitToStartTime.TotalSeconds} секунд. ");
        Server.PrintToChatAll($"{ChatColors.Red}Если не все игроки подключатся вовремя, " +
            $"то придется начинать в меньшинстве!");
        Server.PrintToChatAll($"Если вы нашли ошибки в работе сервера - обратитесь в Техническую поддержку");
        return HookResult.Continue;
    }
    private static void RespawnPlayers()
    {
        Server.ExecuteCommand("mp_forcecamera 0");
        Server.ExecuteCommand("mp_respawn_immunitytime 0");
        Server.ExecuteCommand("mp_teammates_are_enemies 0");
        Server.ExecuteCommand("mp_respawn_on_death_ct 1");
        Server.ExecuteCommand("mp_respawn_on_death_t 1");
    }
    private HookResult OnPlayerConnect(EventPlayerConnectFull @event, GameEventInfo info)
    {
        _timeOfLastPlayerConnect = DateTime.UtcNow;

        if (@event.Userid is null
          || !@event.Userid.IsValid
          || @event.Userid.IsBot)
        {
            Logger.LogInformation("OnPlayerConnect: Некорректный игрок");
            Logger.LogInformation((@event.Userid is null).ToString());
            Logger.LogInformation((!@event.Userid?.IsValid).ToString());
            Logger.LogInformation((@event.Userid?.IsBot).ToString());
        }

        if (@event.Userid is not null && @event.Userid.IsBot)
        {
            Logger.LogInformation("OnPlayerConnect: подключился бот (Userid.IsBot == true). Пропускаю.");
            return HookResult.Continue;
        }

        if (@event.Userid is null
            || !@event.Userid.IsValid)
            return HookResult.Continue;

        var playerSteamId = @event.Userid.SteamID;

        if (playerSteamId == 0 || playerSteamId < 76561197960265729UL || @event.Userid.IsBot)
        {
            Logger.LogInformation($"OnPlayerConnect: steamId={playerSteamId} — считаю это не-человеком (бот/локал). Пропускаю.");
            return HookResult.Continue;
        }

        if (!_handler.ResolvedSteamIds.Contains((long)playerSteamId))
        {
            Logger.LogInformation($"Player {playerSteamId} was not resolved");
            KickPlayer(@event.Userid.UserId);
            return HookResult.Continue;
        }

        if (AmountOfPlayer.Equals(1) && _handler.Configuration is not null)
        {
            Logger.LogInformation("OnPlayerConnect: Включаю разминку");
            StartWarmup((int)(_handler.Configuration.EdgeConnectTimeOnFirstMap - DateTime.UtcNow).TotalSeconds);
        }

        var result = _handler.DefineTeamForPlayer((long)playerSteamId);

        if (@event.Userid!.IsValid && @event.Userid.PlayerPawn.IsValid)
        {
            @event.Userid.ChangeTeam(result);
        }

        var playerTeam = result == CsTeam.Terrorist ? "Terrorist" : "CounterTerrorist";
        Logger.LogInformation($"Игрок {playerSteamId} подключился к команде {playerTeam}");

        var teamId = _handler.GetTeamIdByPlayerId(playerSteamId);
        var teamLeaveInfo = _teamsWhichParticipantLeaves.FirstOrDefault(t => t.TeamId == teamId);

        if (teamLeaveInfo is null || _teamsWhichParticipantLeaves.Count == 0)
        {
            Logger.LogInformation($"OnPlayerConnect: для команды {teamId} записей о ливах нет (player {playerSteamId})");
            return HookResult.Continue;
        }
        
        teamLeaveInfo.MarkReturned(playerSteamId);
        Logger.LogInformation($"OnPlayerConnect: игрок {playerSteamId} помечен как вернувшийся для команды {teamId}");

        _ = AdjustBotsForAllTeams();
        
        if (teamLeaveInfo.HasCurrentLeavers() == false)
        {
            _teamsWhichParticipantLeaves.Remove(teamLeaveInfo);
            Logger.LogInformation($"OnPlayerConnect: удалена запись о ливах для команды {teamId} — никто сейчас не отсутствует.");
        }

        bool anyCurrentLeavers = _teamsWhichParticipantLeaves.Any(t => t.TeamId == teamId && t.HasCurrentLeavers());
        if (!anyCurrentLeavers)
        {
            Logger.LogInformation("OnPlayerConnect: нет активных ливнувших — отменяю таймаут/паузу");
            CancelTimeout();
        }

        return HookResult.Continue;
    }
    private void SwitchMap()
    {
        _timeToSwitchMap = DateTime.MinValue;
        _timeOfLastNotifyAboutConnect = DateTime.UtcNow;
        OnNextMap();
    }
    private void NotifyAboutConnect()
    {
        _timeOfLastNotifyAboutConnect = DateTime.UtcNow;
        var availableSecond = Math.Round((_handler.Configuration!.EdgeConnectTimeOnFirstMap - DateTime.UtcNow).TotalSeconds);
        Server.PrintToChatAll($"{ChatColors.Yellow}До начала матча  {ChatColors.Red}{availableSecond} секунд");
    }
    private void ClearServer()
    {
        _timeToClearServerFromPlayerToPrepare = DateTime.MinValue;
        var players = Utilities.GetPlayers().ToList();
        players.ForEach(p => KickPlayer(p?.UserId));
    }
    private void CheckInformationForShow()
    {
        if (steamIdToShow is not null)
        {
            string title = string.Empty;
            string content = string.Empty;
            if (steamIdToShow.Count.Equals(1))
            {
                title = "Вы выбираете сторону";
                content = "Пропишите !team stay или !team switch";
            }
            else
            {
                title = "Матч отменяется";
                content = "Не все игроки зашли на сервер";
            }
            steamIdToShow.ForEach(steamId =>
            {
                if (steamId < 76561197960265729 || steamId == 0)
                {
                    return;
                }

                var player = Utilities.GetPlayerFromSteamId((ulong)steamId);

                if (player is null)
                {
                    Logger.LogWarning($"[CheckInformationForShow] Не найден игрок по SteamID: {steamId}");
                    return;
                }

                if (!_handler.TeamSwitched)
                {
                    player.PrintToCenterHtml(GetTextHtml(title, content));
                }
            });
        }
    }
    private void OnAllConnected()
    {
        if (PlayersCount < _handler.PlayersAmount)
        {
            TryCancelMatch();
            return;
        }
        if (!_recordingStarted)
        {
            _recordingStarted = true;
            StartRecordDemo();
        }
        
        StartSideApplyingProcedure();
        _timeOfLastNotifyAboutConnect = DateTime.MinValue;
        _handler.LiveLaunched = true;
        _ = _handler.StartMatch();
    }
    private bool ShouldSwitchTeams()
    {
        int maxRounds = ConVar.Find("mp_maxrounds")?.GetPrimitiveValue<int>() ?? 24;
        int overtimeMaxRounds = ConVar.Find("mp_overtime_maxrounds")?.GetPrimitiveValue<int>() ?? 6;

        if (_roundsPlayed == maxRounds / 2)
            return true;

        if (_roundsPlayed > maxRounds && overtimeMaxRounds > 0)
        {
            int roundsSinceOvertimeStart = _roundsPlayed - maxRounds;
            if (roundsSinceOvertimeStart % (overtimeMaxRounds / 2) == 0)
                return true;
        }

        return false;
    }
    private void PauseMatch()
    {
        Logger.LogInformation("PauseMatch: Матч установлен на паузу");
        Server.ExecuteCommand("mp_pause_match");
        _isPaused = true;
        _timeOfEndTimeout = DateTime.UtcNow + _timeoutExpiration;
        Logger.LogInformation($"PauseMatch: Таймер закончится в: {_timeOfEndTimeout}");
        _needPause = false;
    }
    private HookResult OnRoundPrestart(EventRoundPrestart @e, GameEventInfo info)
    {
        Logger.LogInformation($"OnRoundPrestart: _roundsPlayed = {_roundsPlayed}");

        if (_roundsPlayed == 0 && _handler.State != State.Warmup)
        {
            Logger.LogInformation($"OnRoundPrestart: Проверяю состав команд в начале игры: {PlayersCount}, {_handler.PlayersAmount}");

            if (PlayersCount < _handler.PlayersAmount)
            {
                Logger.LogInformation("OnRoundPrestart: На момент начала игры не все игроки на месте. Отменяю матч");
                TryCancelMatch();

                return HookResult.Continue;
            }

            if (PlayersCount > _handler.PlayersAmount)
            {
                Logger.LogInformation("OnRoundPrestart: На момент начала игры на сервере лишние игроки. Отменяю матч");
                TryCancelMatch();

                return HookResult.Continue;
            }
        }

        if (_needPause)
        {
            PauseMatch();
        }

        return HookResult.Continue;
    }
    private HookResult OnRoundEnd(EventRoundEnd @e, GameEventInfo info)
    {
        Logger.LogInformation($"OnRoundEnd: Reason: {@e.Reason}, Message: {@e.Message}, Winner: {@e.Winner}, _handler.State = {_handler.State}");

        if (_handler.State == State.Playing)
            _roundsPlayed++;

        if (_handler.State == State.Knife && _knifeInProgress == true)
        {
            if (_handler.ApplyKnifeRoundResults)
            {
                _handler.SetLastMapPickTeamWinner((byte)(e.Winner));
                steamIdToShow = new()
                {
                    (ulong)_handler.GetPlayerForSideApplying()
                };
                CheckInformationForShow();
                StartWarmup((int)_defaultTimeSpanAboutNotification.TotalSeconds);
                Logger.LogInformation("Начало смены сторон после ножевого раунда");
                _timeOfStartTeamChoosing = DateTime.UtcNow;
            }

            _knifeInProgress = false;
            _startOfKnifeRound = DateTime.MinValue;
            _handler.State = State.Warmup;

            Logger.LogInformation("[KnifeRound] Ножевой раунд завершён, переход к выбору стороны.");

            return HookResult.Continue;
        }

        if (_knifeInProgress == true)
        {
            _handler.State = State.Knife;
        }

        if (ShouldSwitchTeams())
        {
            Logger.LogInformation($"Смена сторон на {_roundsPlayed}-м раунде");
            _handler.SwitchTeams();
        }

        return HookResult.Continue;
    }
    private void TryCancelMatch()
    {
        Server.PrintToChatAll($"Не все игроки зашли на матч.");
        Server.PrintToChatAll($"Выполняется попытка {ChatColors.Red}{"отмены"} матча");
        _ = _handler.CancelMatch().ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully)
                _canceled = true;
        });
        _lastNotifyAboutCancel = DateTime.UtcNow + _cancellationNotifyFrequency;
    }
    private void TeamChooseCommandHandler(CCSPlayerController? caller, CommandInfo info)
    {
        if (caller is null || info.ArgCount < 2) return;
        if (caller is null || caller.IsBot
            || !caller.IsValid
            || caller.SteamID != (ulong)_handler.GetPlayerForSideApplying())
            return;
        var userChoose = info.ArgByIndex(1);
        if (_handler.TeamSwitched || (!userChoose.Equals("stay") && !userChoose.Equals("switch")))
            return;
        var action = userChoose.Equals("switch");
        OnTeamChoosed(action);
    }
    private void CancelTimeout()
    {
        Logger.LogInformation("Матч возобновлен");
        _timeOfEndTimeout = DateTime.MinValue;
        _isPaused = false;

        foreach (var player in Utilities.GetPlayers().Where(p => p.IsValid && !p.IsBot && p.UserId is not null))
        {
            player.PrintToCenterHtml(GetTextHtml("Перерыв", "Матч возобновлен"));
        }

        Server.ExecuteCommand("mp_unpause_match");
    }
    private void ForceWinForTeam(CsTeam winnerTeam, long teamId)
    {
        var teamName = winnerTeam == CsTeam.CounterTerrorist ? "CT" : "T";
        Server.PrintToChatAll($"{ChatColors.Green}Матч завершён! Победитель — команда {teamName}");
        _logger.LogInformation($"Форсирование победы команды {teamName}");

        Thread.Sleep(3000);
        _handler.ForceWinForTeam(teamId);
    }
    private void OnTick()
    {
        if (!_handler.Initialized)
        {
            _ = InitServer();
        }
        else
        {
            if (_handler.Initialized && _firstTick)
            {
                ExecFreezeTime();
                _firstTick = false;
            }
            if (_timeToSwitchMap < DateTime.UtcNow && _timeToSwitchMap != DateTime.MinValue)
                SwitchMap();

            if (_timeOfLastNotifyAboutConnect + _frequencyOfNotifyConnectTime < DateTime.UtcNow &&
                _timeOfLastNotifyAboutConnect != DateTime.MinValue)
                NotifyAboutConnect();

            if (_timeToClearServerFromPlayerToPrepare < DateTime.UtcNow
                && _timeToClearServerFromPlayerToPrepare != DateTime.MinValue)
                ClearServer();

            if (_timeOfStartTeamChoosing != DateTime.MinValue &&
                DateTime.UtcNow - _timeOfStartTeamChoosing > _defaultTimeSpanAboutNotification
                && !_handler.TeamSwitched)
                OnTeamChoosed(true);

            if ((_handler.CurrentMap != Server.MapName && _handler.Initialized)
                || !_isMapChangedForApplyingTvEnable)
            {
                if (!_handler.StartMap.All(char.IsDigit))
                {
                    _mapPrepare = false;
                    _isMapChangedForApplyingTvEnable = true;
                    Server.ExecuteCommand($"changelevel {_handler.CurrentMap}");
                    _teamsWhichParticipantLeaves.Clear();
                }
            }

            if (_isPaused && _timeOfEndTimeout <= DateTime.UtcNow)
                HandleMomentWhenMatchPaused();

            if (EveryoneConnected() &&
                !_handler.LiveLaunched &&
                    _timeOfLastPlayerConnect + _delayToWaitBeforeStartingSideApplying < DateTime.UtcNow)
                OnAllConnected();

            if (!_canceled && _lastNotifyAboutCancel < DateTime.UtcNow && ((!_handler.LiveLaunched
                && Server.MapName == _handler.StartMap
                && _handler.Configuration is not null
                && _handler.Configuration.EdgeConnectTimeOnFirstMap < DateTime.UtcNow
                && !_isPaused)
                || (_handler.LiveLaunched
                && PlayersCount == 0
                && !_mapPrepare)))
                TryCancelMatch();

            if (!_handler.LiveLaunched
                && Server.MapName != _handler.StartMap
                && _handler.Configuration is not null
                && _handler.Configuration.EdgeConnectTimeOnFirstMap < DateTime.UtcNow)
                OnAllConnected();
        }
    }

    public override void Load(bool hotReload)
    {
        Logger.LogInformation("============CS2TestPlugin is loaded============");
        ExecServerCfg();
        RegisterEventHandler<EventCsWinPanelMatch>(OnMapEnd);
        RegisterEventHandler<EventPlayerConnectFull>(OnPlayerConnect);
        RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);
        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterEventHandler<EventRoundEnd>(OnRoundEnd);
        RegisterEventHandler<EventRoundPrestart>(OnRoundPrestart);
        AddCommand("css_team", "", TeamChooseCommandHandler);
    }
    private bool BotsOnServer => Utilities.GetPlayers().Any(p => p.IsBot);
    private bool EveryoneConnected()
    {
        var avaialble = Utilities.GetPlayers()
        .Where(c => !c.IsBot && c.IsValid && !c.IsHLTV)
        .Select(t => (long)t.SteamID);

        var result = _handler.ResolvedSteamIds.Intersect(avaialble);
        return result.Count().Equals(_handler.PlayersAmount);
    }
    private int PlayersCount => Utilities.GetPlayers()
        .Where(c => !c.IsBot && c.IsValid && !c.IsHLTV)
        .Select(t => (long)t.SteamID).Intersect(_handler.ResolvedSteamIds)
        .Count();
    private List<ulong> SteamIds => Utilities
        .GetPlayers()
        .Where(p => !p.IsBot && p.IsValid)
        .Select(p => p.SteamID).ToList();
    private void TeamSwitch()
    {
        _handler.SwitchTeams();
        var neededPlayers = Utilities.GetPlayers().Where(p => !p.IsBot && p.IsValid);
        foreach (var player in neededPlayers)
            player.ChangeTeam(_handler.DefineTeamForPlayer((long)player.SteamID));
    }
    private void StartSideApplyingProcedure()
    {
        Logger.LogInformation("Запуск процедуры определения стороны");
        if (_knifeInProgress)
        {
            Logger.LogInformation("Ножевой раунд в процессе — отложить StartWarmup/выбор сторон");
            return;
        }
        if (_handler.ShouldIStartKnifeRound() && !_handler.CurrentMap.All(char.IsDigit))
        {
            Server.PrintToChatAll($"{ChatColors.Yellow}Нужно сыграть ножевой раунд");
            StartKnifeRound();
        }
        else
        {
            if (!_handler.CurrentMap.All(char.IsDigit))
            {
                Logger.LogInformation("Победитель определен заранее");
                Server.PrintToChatAll($"{ChatColors.Purple}Победитель определен заранее");
            }
            steamIdToShow = new() { (ulong)_handler.GetPlayerForSideApplying() };
            CheckInformationForShow();
            Server.NextFrame(() => StartWarmup((int)_defaultTimeSpanAboutNotification.TotalSeconds));
            Logger.LogInformation("Начало смены сторон без ножевого раунда");
            _timeOfStartTeamChoosing = DateTime.UtcNow;
        }
    }


    private HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
    {
        ulong steamId = 0;

        Logger.LogInformation($"SteamId ливнувшего игрока из @event: {@event.Userid?.SteamID.ToString()}");

        if (@event.Userid is null
          || !@event.Userid.IsValid
          || @event.Userid.IsBot)
        {
            Logger.LogInformation("Некорректный игрок");
            Logger.LogInformation((@event.Userid is null).ToString());
            Logger.LogInformation((!@event.Userid?.IsValid).ToString());
            Logger.LogInformation((@event.Userid?.IsBot).ToString());
        }

        if (@event.Userid is not null && @event.Userid.IsValid)
        {
            steamId = @event.Userid.SteamID;
            Logger.LogInformation($"SteamId ливнувшего игрока из UserId: {steamId.ToString()}");
        }
        else if (!string.IsNullOrEmpty(@event.Networkid) && ulong.TryParse(@event.Networkid, out var parsedId))
        {
            steamId = parsedId;
            Logger.LogInformation($"SteamId ливнувшего игрока из NetworkId: {steamId.ToString()}");
        }

        if (steamId == 0)
        {
            Logger.LogWarning("Не удалось получить SteamID при дисконнекте");
            return HookResult.Continue;
        }

        if (_handler.State == State.Knife || _handler.State == State.Playing)
        {
            PauseMatchIfNeeded(steamId);
        }

        return HookResult.Continue;
    }
    private bool ForceWinIfNeed()
    {
        if (_handler.Configuration is null)
            return false;

        var teamsSnapshot = _teamsWhichParticipantLeaves.ToList();

        foreach (var teamInfo in teamsSnapshot)
        {
            var teamId = teamInfo.TeamId;
            var winnerTeamId = _handler.Configuration!.Teams.Where(t => t.Id != teamId).First().Id;

            Logger.LogInformation("ForceWinIfNeed: проверяю состояние команды");
            var playersInTeam = Utilities.GetPlayers()
                .Where(pl => pl is not null && pl.IsValid && !pl.IsBot)
                .Where(pl => _handler.GetTeamIdByPlayerId(pl.SteamID) == teamId)
                .ToList();

            _logger.LogInformation($"ForceWinIfNeed (pre-check): team {teamId}: realPlayers={playersInTeam.Count}, currentLeavers={teamInfo.CurrentLeavers.Count}");

            if (playersInTeam.Count == 0)
            {
                CsTeam winnerTeam;
                if (_handler.Configuration.Teams?.Count > 0)
                {
                    winnerTeam = teamId == _handler.Configuration.Teams[0].Id
                        ? CsTeam.Terrorist
                        : CsTeam.CounterTerrorist;
                }
                else
                {
                    winnerTeam = CsTeam.CounterTerrorist;
                }

                var winnerTeamName = winnerTeam == CsTeam.CounterTerrorist ? "CT" : "T";
                var loserTeamName = winnerTeam == CsTeam.CounterTerrorist ? "T" : "CT";

                Server.PrintToChatAll($"{ChatColors.Red}Команда {loserTeamName} покинула матч. Победитель — команда {winnerTeamName}");
                _logger.LogInformation($"ForceWinIfNeed: команда {teamId} пуста — форсирую победу команды {winnerTeamName}");

                CancelTimeout();
                ForceWinForTeam(winnerTeam, winnerTeamId);
                return true;
            }
        }
        return false;
    }
    private void HandleMomentWhenMatchPaused()
    {

        if (!_isPaused || _timeOfEndTimeout > DateTime.UtcNow)
            return;

        Logger.LogInformation($"HandleMomentWhenMatchPaused: Таймер паузы истёк: {_timeOfEndTimeout}, проверяю команды...");

        _logger.LogInformation($"HandleMomentWhenMatchPaused: {_timeOfEndTimeout}. Проверяю состояния команд...");

        if (ForceWinIfNeed())
            return;

        CancelTimeout();

        Server.NextFrame(() =>
        {
            bool botsAdded = AdjustBotsForAllTeams();
            _logger.LogInformation($"AdjustBotsForAllTeams после unpause завершено. added? {botsAdded}");
        });
        
        _logger.LogInformation($"HandleMomentWhenMatchPaused: обработка завершена.");
    }
    private void PauseMatchIfNeeded(ulong playerSteamId)
    {
        var teamId = _handler.GetTeamIdByPlayerId(playerSteamId);

        var teamLeaveInfo = _teamsWhichParticipantLeaves.FirstOrDefault(s => s.TeamId == teamId);

        if (teamLeaveInfo is null)
        {
            teamLeaveInfo = new TeamLeaveInformation { TeamId = teamId };
            _teamsWhichParticipantLeaves.Add(teamLeaveInfo);
        }

        bool registerFirstTime = teamLeaveInfo.RegisterLeave(playerSteamId);

        if (_handler.State != State.Playing
            || _timeToSwitchMap != DateTime.MinValue
            || _isPaused)
        {
            Logger.LogInformation("Пауза не нужна");
            return;
        }

        Logger.LogInformation($"PauseMatchIfNeeded: team={teamId}, player={playerSteamId}, registerFirstTime={registerFirstTime}, currentLeavers={teamLeaveInfo.CurrentLeavers.Count}");
        Logger.LogInformation("Информация о паузе:");
        Logger.LogInformation(registerFirstTime.ToString());

        if (registerFirstTime)
        {
            _needPause = true;
        }
    }
    

    private void StartRecordDemo() => Server.ExecuteCommand($"tv_record " +
        $"{_handler.Configuration!.Id}_{Server.MapName}");
    private void StartKnifeRound()
    {
        Logger.LogInformation("Начало ножевого раунда...");

        ExecKnifeCfg();

        _knifeInProgress = true;
        _startOfKnifeRound = DateTime.UtcNow;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5));

                Server.NextFrame(() =>
                {
                    try
                    {
                        Logger.LogInformation("Ножевой раунд: выдаю ножи игрокам.");

                        var players = Utilities.GetPlayers()
                            .Where(p => p is not null && p.IsValid && !p.IsBot)
                            .ToList();

                        foreach (var p in players)
                        {
                            if (p is null || !p.IsValid) continue;
                            p.RemoveWeapons();
                            p.GiveNamedItem("weapon_knife");
                            Logger.LogInformation($"Игрок {p.PlayerName} получил нож");
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError($"Ошибка при выдаче ножей в NextFrame: {ex}");
                        _startOfKnifeRound = DateTime.MinValue;
                        _knifeInProgress = false;
                    }
                });
            }
            catch (Exception ex)
            {
                Logger.LogError($"Ошибка в фоновой задаче StartKnifeRound: {ex}");
                Server.NextFrame(() =>
                {
                    _startOfKnifeRound = DateTime.MinValue;
                    _knifeInProgress = false;
                });
            }
        });
    }

    private bool AdjustBotsForAllTeams()
    {
        // защита от параллельных вызовов
        if (Interlocked.CompareExchange(ref _botAdjustFlag, 1, 0) == 1)
        {
            _logger.LogInformation("AdjustBotsForAllTeams: вызов уже выполняется, пропускаю.");
            return false;
        }

        try
        {
            _logger.LogInformation("AdjustBotsForAllTeams: начинаю пересчёт ботов...");

            int totalBotsToAdd = 0;
            var teamInfos = _teamsWhichParticipantLeaves.ToList();

            foreach (var teamInfo in teamInfos)
            {
                var teamId = teamInfo.TeamId;

                var playersInTeam = Utilities.GetPlayers()
                    .Where(pl => pl is not null && pl.IsValid && !pl.IsBot)
                    .Where(pl => _handler.GetTeamIdByPlayerId(pl.SteamID) == teamId)
                    .ToList();

                _logger.LogInformation($"AdjustBotsForAllTeams: teamId={teamId}, realPlayers={playersInTeam.Count}, currentAbsent={teamInfo.CurrentLeavers.Count}");

                if (playersInTeam.Count == 0)
                {
                    _logger.LogInformation($"AdjustBotsForAllTeams: команда {teamId} пуста — форсирую победу.");
                    _ = ForceWinIfNeed();
                    return false;
                }

                int botsToAdd = teamInfo.CurrentLeavers.Count;
                totalBotsToAdd += botsToAdd;

                _logger.LogInformation($"AdjustBotsForAllTeams: в команду {teamId} добавлено ботов: {botsToAdd}");
            }
            _logger.LogInformation($"AdjustBotsForAllTeams: всего добавлено ботов: {totalBotsToAdd}");

            Server.ExecuteCommand("bot_quota_mode fill");
            Server.ExecuteCommand($"bot_quota {_handler.PlayersAmount}");
            
            return totalBotsToAdd > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError($"AdjustBotsForAllTeams: исключение: {ex}");
            return false;
        }
        finally
        {
            Interlocked.Exchange(ref _botAdjustFlag, 0);
        }
    }

    private void ExecFreezeTime()
    {
        var serverCfg = _handler.Configuration!.Cfg;

        Server.ExecuteCommand($"mp_freezetime {serverCfg.FreezeTime}");
        Server.ExecuteCommand($"mp_friendlyfire {(serverCfg.FriendlyFire ? 1 : 0)}");
    }
    private void ExecKnifeCfg()
    {
        Logger.LogInformation("Применение конфига для ножевого раунда");

        // var cfg = _gameConfigs.getKnifeCfg();

        // foreach (var c in cfg)
        // {
        //     Server.ExecuteCommand(c);
        // }

        Server.ExecuteCommand("mp_respawn_on_death_ct 0");
        Server.ExecuteCommand("mp_buytime 0");
        Server.ExecuteCommand("mp_respawn_on_death_t 0");
        Server.ExecuteCommand("mp_ct_default_secondary \"\"");
        Server.ExecuteCommand("mp_free_armor 1");
        Server.ExecuteCommand("mp_warmup_end");
        Server.ExecuteCommand("mp_restartgame 1");
        Server.ExecuteCommand("mp_give_player_c4 0");
        Server.ExecuteCommand("mp_maxmoney 0");
        Server.ExecuteCommand("mp_startmoney 0");
        Server.ExecuteCommand("mp_roundtime 1.92");
        Server.ExecuteCommand("mp_roundtime_defuse 1.92");
        Server.ExecuteCommand("mp_roundtime_hostage 1.92");
        Server.ExecuteCommand("mp_t_default_secondary \"\"");
    }
    private void ExecServerCfg()
    {
        Logger.LogInformation("Применение стандартного конфига");

        // var cfg = _gameConfigs.getServerCfg();

        // foreach (var c in cfg)
        // {
        //     Server.ExecuteCommand(c);
        // }

        Server.ExecuteCommand("bot_quota 0");
        Server.ExecuteCommand("bot_kick");
        Server.ExecuteCommand("mp_respawn_on_death_ct 1");
        Server.ExecuteCommand("mp_respawn_on_death_t 1");
        Server.ExecuteCommand("sv_minupdaterate 128");
        Server.ExecuteCommand("sv_maxupdaterate 128");
        Server.ExecuteCommand("tv_snapshotrate 128");
        Server.ExecuteCommand("tv_enable 1");
        Server.ExecuteCommand("tv_enable1 1");
        Server.ExecuteCommand("tv_dispatchmode 0");
        Server.ExecuteCommand("sv_maxusrcmdprocessticks 3");
        Server.ExecuteCommand("sv_max_dropped_packets_to_process 3");
        Server.ExecuteCommand("sv_qmm_record_delay_safe_sec 17");
        Server.ExecuteCommand("tv_allow_autorecording_index 0");
        Server.ExecuteCommand("sv_steamauth_enforce 1");
        Server.ExecuteCommand("mp_autokick 0");
        Server.ExecuteCommand("sv_qmm_disconnect_grace_time 0");
        Server.ExecuteCommand("sv_matchend_drops_enabled 0");
        Server.ExecuteCommand("sv_damage_print_enable 0");
        Server.ExecuteCommand("sv_reliableavatardata 2");
        Server.ExecuteCommand("sv_invites_only_mainmenu 1");
        Server.ExecuteCommand("mp_spectators_max 10");
        Server.ExecuteCommand("sv_matchpause_auto_5v5 0");
        Server.ExecuteCommand("sv_clockcorrection_msecs 0");
        Server.ExecuteCommand("mp_overtime_enable 1");
        Server.ExecuteCommand("mp_warmup_pausetimer 1");
        Server.ExecuteCommand("mp_warmuptime 3600");
        Server.ExecuteCommand("mp_competitive_endofmatch_extra_time 155");
        Server.ExecuteCommand("sv_qmm_abort_match_missing_player 0");
        Server.ExecuteCommand("mp_warmuptime_all_players_connected 0");
        Server.ExecuteCommand("sv_spec_hear 4");
        Server.ExecuteCommand("tv_relayradio 0");
        Server.ExecuteCommand("sv_vote_allow_spectators 0");
        Server.ExecuteCommand("sv_vote_issue_loadbackup_spec_only 0");
        Server.ExecuteCommand("sv_vote_issue_loadbackup_spec_authoritative 0");
        Server.ExecuteCommand("sv_vote_issue_pause_match_spec_only 1");
        Server.ExecuteCommand("sv_vote_creation_timer 25");
        Server.ExecuteCommand("sv_vote_failure_timer 25");
        Server.ExecuteCommand("sv_vote_command_delay 0");
        Server.ExecuteCommand("sv_occlude_players 0");
        Server.ExecuteCommand("sv_force_transmit_players 1");
        Server.ExecuteCommand("sv_force_transmit_ents 1");
        Server.ExecuteCommand("mp_team_timeout_time 30");
        Server.ExecuteCommand("mp_team_timeout_max 4");
        Server.ExecuteCommand("sv_holiday_mode 0");
        Server.ExecuteCommand("cash_team_bonus_shorthanded 0");
        Server.ExecuteCommand("game_mode 1");
        Server.ExecuteCommand("game_type 0");
        Server.ExecuteCommand("log on");
        Server.ExecuteCommand("mp_logdetail 3");
        Server.ExecuteCommand("mp_logdetail_items 1");
        Server.ExecuteCommand("mp_logmoney 2");
        Server.ExecuteCommand("sv_gameinstructor_disable 1");
        Server.ExecuteCommand("sv_lan 0");
        Server.ExecuteCommand("sv_competitive_official_5v5 1");
        Server.ExecuteCommand("sv_hibernate_when_empty 0");
        Server.ExecuteCommand("sv_hibernate_postgame_delay 0");
        Server.ExecuteCommand("sv_maxcmdrate 0");
        Server.ExecuteCommand("sv_maxrate 0");
        Server.ExecuteCommand("sv_mincmdrate 128");
        Server.ExecuteCommand("mp_give_player_c4 0");
        Server.ExecuteCommand("sv_pure_kick_clients 0");
        Server.ExecuteCommand("sv_logfile 1");
        Server.ExecuteCommand("mp_backup_round_file \"backup\"");
        Server.ExecuteCommand("mp_backup_round_file_pattern \"%prefix%_%date%_%time%_%team1%_%team2%_%map%_r%round%.txt\"");
        Server.ExecuteCommand("tv_allow_camera_man 1");
        Server.ExecuteCommand("tv_allow_static_shots 1");
        Server.ExecuteCommand("tv_autorecord 0");
        Server.ExecuteCommand("tv_autoretry 1");
        Server.ExecuteCommand("tv_chatgroupsize 0");
        Server.ExecuteCommand("tv_chattimelimit 10");
        Server.ExecuteCommand("tv_debug 0");
        Server.ExecuteCommand("tv_delay 60");
        Server.ExecuteCommand("tv_delay1 60");
        Server.ExecuteCommand("tv_delaymapchange 1");
        Server.ExecuteCommand("tv_deltacache 2");
        Server.ExecuteCommand("tv_maxclients 0");
        Server.ExecuteCommand("tv_maxrate 0");
        Server.ExecuteCommand("tv_nochat 1");
        Server.ExecuteCommand("tv_overridemaster 1");
        Server.ExecuteCommand("tv_timeout 60");
        Server.ExecuteCommand("tv_transmitall 1");
        Server.ExecuteCommand("tv_advertise_watchable 1");
        Server.ExecuteCommand("tv_relaytextchat 0");
        Server.ExecuteCommand("motdfile \" \"");
        Server.ExecuteCommand("writeid");
        Server.ExecuteCommand("writeip");
    }
    private void ExecLiveCfg()
    {
        Logger.LogInformation("Применение конфига для игры");

        var isAim = _handler.Configuration!.PlayingMaps.First().Map.All(char.IsDigit);
        // var cfg = _gameConfigs.getLiveCfg(serverCfg);

        // foreach (var c in cfg)
        // {
        //     Server.ExecuteCommand(c);
        // }
        var serverCfg = _handler.Configuration!.Cfg;

        Server.ExecuteCommand("mp_forcecamera 1");
        Server.ExecuteCommand("mp_warmup_end");
        Server.ExecuteCommand("mp_respawn_on_death_ct 0");
        Server.ExecuteCommand("mp_respawn_on_death_t 0");
        Server.ExecuteCommand("mp_free_armor 0");
        Server.ExecuteCommand("mp_warmup_pausetimer 0");
        Server.ExecuteCommand("mp_warmuptime 60");
        Server.ExecuteCommand("mp_maxmoney 16000");
        Server.ExecuteCommand("mp_startmoney 800");
        Server.ExecuteCommand("mp_join_grace_time 30");
        Server.ExecuteCommand("mp_limitteams 0");
        Server.ExecuteCommand("mp_match_end_restart 1");
        Server.ExecuteCommand("mp_playerid 0");
        Server.ExecuteCommand("mp_round_restart_delay 3");
        Server.ExecuteCommand("mp_tkpunish 0");
        Server.ExecuteCommand("mp_endmatch_votenextmap 0");
        Server.ExecuteCommand("mp_match_restart_delay 120");
        Server.ExecuteCommand("mp_autoteambalance 1");
        Server.ExecuteCommand("mp_c4timer 40");
        Server.ExecuteCommand("mp_autokick 0");
        Server.ExecuteCommand("sv_record_item_time_data 1");
        Server.ExecuteCommand("mp_disconnect_kills_players 0");
        Server.ExecuteCommand("spec_freeze_time 3");
        Server.ExecuteCommand("spec_freeze_time_lock 2");
        Server.ExecuteCommand("spec_freeze_deathanim_time 0");
        Server.ExecuteCommand("mp_overtime_halftime_pausetimer 0");
        Server.ExecuteCommand("mp_overtime_maxrounds 6");
        Server.ExecuteCommand("mp_overtime_startmoney 10000");
        Server.ExecuteCommand("mp_halftime_pausematch 0");
        Server.ExecuteCommand("mp_halftime_duration 30");
        Server.ExecuteCommand("mp_halftime_pausetimer 0");
        Server.ExecuteCommand("mp_restartgame 3");
        Server.ExecuteCommand("mp_give_player_c4 1");
        Server.ExecuteCommand("mp_ct_default_secondary \"weapon_hkp2000\"");
        Server.ExecuteCommand("mp_t_default_secondary \"weapon_glock\"");

        Server.ExecuteCommand($"mp_freezetime {serverCfg.FreezeTime}");
        Server.ExecuteCommand($"mp_friendlyfire {(serverCfg.FriendlyFire ? 1 : 0)}");
        Server.ExecuteCommand("mp_maxrounds 24");
        Server.ExecuteCommand("mp_roundtime 1.92");
        Server.ExecuteCommand("mp_roundtime_hostage 1.92");
        Server.ExecuteCommand("mp_roundtime_defuse 1.92");
        Server.ExecuteCommand("sv_deadtalk true");
        Server.ExecuteCommand("cash_team_elimination_hostage_map_t 3000");
        Server.ExecuteCommand("cash_team_elimination_hostage_map_ct 3000");
        Server.ExecuteCommand("cash_team_win_by_defusing_bomb 3500");
        Server.ExecuteCommand("cash_team_win_by_hostage_rescue 2900");
        Server.ExecuteCommand("cash_team_rescued_hostage 600");
        Server.ExecuteCommand("cash_team_hostage_interaction 600");
        Server.ExecuteCommand("cash_player_interact_with_hostage 300");


        if (isAim)
        {
            Server.ExecuteCommand("mp_halftime_duration 0");
            Server.ExecuteCommand("mp_halftime_pausematch 0");
            Server.ExecuteCommand("cash_team_bonus_shorthanded 0");
        }
        else
        {
            Server.ExecuteCommand("mp_buytime 20");
            Server.ExecuteCommand("cash_team_bonus_shorthanded 1000");
        }
    }
    private void StartLiveMatch()
    {
        Logger.LogInformation("Начало матча");
        ExecLiveCfg();
        _handler.State = State.Playing;
    }
    private void ExecWarmupCfg(int warmupTime)
    {
        Logger.LogInformation("Применение конфига для разминки");

        // var cfg = _gameConfigs.getWarmupCfg(warmupTime);

        // foreach (var c in cfg)
        // {
        //     Server.ExecuteCommand(c);
        // }

        Server.ExecuteCommand($"mp_warmuptime {warmupTime}");
        Server.ExecuteCommand("mp_respawn_on_death_ct 1");
        Server.ExecuteCommand("mp_respawn_on_death_t 1");
        Server.ExecuteCommand("mp_maxmoney 60000");
        Server.ExecuteCommand("mp_startmoney 60000");
        Server.ExecuteCommand("mp_free_armor 1");
        Server.ExecuteCommand("mp_warmup_start");
        Server.ExecuteCommand("mp_forcecamera 0");
        Server.ExecuteCommand("mp_respawn_immunitytime 0");
        Server.ExecuteCommand("mp_teammates_are_enemies 0");
    }
    private void StartWarmup(int warmupTime)
    {
        Logger.LogInformation("Начало разминки");
        ExecWarmupCfg(warmupTime);
        _handler.State = State.Warmup;
    }

}
