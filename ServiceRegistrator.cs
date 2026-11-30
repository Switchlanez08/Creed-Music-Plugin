using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.CreedMusic;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<AppleApiClient>();
        serviceCollection.AddSingleton<TopTracksService>();
        serviceCollection.AddSingleton<ArtistFactsService>();
        serviceCollection.AddSingleton<LastFmClient>();
    }
}
