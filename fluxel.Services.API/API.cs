using System.Threading.Tasks;
using fluxel.Config;
using fluxel.Services.API.Components;
using fluxel.Services.API.Components.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace fluxel.Services.API;

internal abstract class API
{
    internal static async Task Main(string[] args)
    {
        var (builder, config) = SharedStartup.CreateDefault();
        builder.Services.ParseConfiguration<DiscordConfig>("DISCORD");
        builder.Services.ParseConfiguration<SteamConfig>("STEAM");
        builder.Services.AddHostedService<ValkeyListener>();
        builder.Services.AddSingleton<AuthModuleManager>();
        builder.SetupAPI(config);
        builder.SetupPostgres();

        var host = builder.Build();
        host.RegisterControllers(typeof(API).Assembly);
        await host.RunAsync();
    }
}
