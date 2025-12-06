using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CS2TestPlugin
{
    public class ServiceInjection : IPluginServiceCollection<ManagingPlugin>
    {
        public void ConfigureServices(IServiceCollection serviceCollection)
        {
            serviceCollection
                .AddLogging()
                .AddScoped<GameHandler>()
                .AddScoped<ServerSource>()
                .AddSingleton(new HttpClient());
        }
    }
}
