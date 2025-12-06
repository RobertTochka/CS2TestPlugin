using Polly.Contrib.WaitAndRetry;
using Polly;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;

namespace CS2TestPlugin
{
    public class ServerSource
    {
        private readonly HttpClient _client;
        private readonly ILogger<ServerSource> _logger;

        private string? RemoteHost =>  "compete.wtf";

        private string? ServiceKey => "PeterPARKERhaha";

        private IAsyncPolicy retryPolicy = Policy
          .Handle<HttpRequestException>()
          .WaitAndRetryAsync(Backoff.ExponentialBackoff(
              TimeSpan.FromSeconds(1),
              7));
        private string Api => $"https://{RemoteHost}/api/gameserver/";
        public ServerSource(HttpClient client, ILogger<ServerSource> logger) 
        {
            _client = client;
            _logger = logger;
            _logger.LogInformation($"УДАЛЕННЫЙ ХОСТ - {RemoteHost}");
        }
        private void SetToken() => _client.DefaultRequestHeaders.Authorization = new("Bearer", ServiceKey);
        private async Task<InitialConfiguration> GetConfig(int port)
        {
            Console.WriteLine("Попытка получения конфига");
            SetToken();
            var res = await _client.GetAsync($"{Api}initial-config/{port}");
            res.EnsureSuccessStatusCode();
            return await res.Content.ReadFromJsonAsync<InitialConfiguration>() ?? throw new HttpRequestException();

        }
        public async Task<InitialConfiguration> GetConfigWithRetry(int port)
       => await retryPolicy.ExecuteAsync(() => GetConfig(port));
        private async Task NotifyAboutAllConnected(long lobbyId)
        {
            SetToken();
            var res = await _client.PostAsync($"{Api}confirm-playing/{lobbyId}", null);
            res.EnsureSuccessStatusCode();
        }
        public async Task NotifyAboutAllConnectedWithRetry(long lobbyId) =>
            await retryPolicy.ExecuteAsync(() =>  NotifyAboutAllConnected(lobbyId));
        private async Task<MapEndInformation> NotifyAboutMapEnd(long lobbyId)
        {
            SetToken();
            var res = await _client.PostAsync($"{Api}map-ended/{lobbyId}", null);
            res.EnsureSuccessStatusCode();
            return await res.Content.ReadFromJsonAsync<MapEndInformation>() ?? throw new HttpRequestException();
        }
        public async Task<MapEndInformation> NotifyAboutMapEndWithRetry(long lobbyId) =>
            await retryPolicy.ExecuteAsync(() => NotifyAboutMapEnd(lobbyId));
        private async Task NotifyAboutLobbyCancelation(long lobbyId)
        {
            SetToken();
            var res = await _client.PostAsync($"{Api}lobby-canceled/{lobbyId}", null);
            res.EnsureSuccessStatusCode();
        }
        public async Task NotifyAboutLobbyCancelationWithRetry(long lobbyId) => 
            await retryPolicy.ExecuteAsync(() => NotifyAboutLobbyCancelation(lobbyId));

        private async Task NotifyAboutForceWin(long lobbyId, long teamId)
        {
            SetToken();
            var res = await _client.PostAsync($"{Api}force-win?lobbyId={lobbyId}&teamId={teamId}", null);
            res.EnsureSuccessStatusCode();
        }
        public async Task NotifyAboutForceWinWithRetry(long lobbyId, long teamId) =>
            await retryPolicy.ExecuteAsync(() => NotifyAboutForceWin(lobbyId, teamId));
    }
}
