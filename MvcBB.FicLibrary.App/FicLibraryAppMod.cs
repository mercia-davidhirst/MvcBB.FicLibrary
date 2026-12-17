using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MvcBB.FicLibrary.App.ViewComponents;
using MvcBB.ModKit;
using MvcBB.Shared.Services;

namespace MvcBB.FicLibrary.App
{
    public class FicLibraryAppMod : IAppMod
    {
        public const string ModId = "ficlibrary";
        public const string HttpClientName = "FicLibraryApi";

        public string Id => ModId;
        public string Name => "Fic Library";

        public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        {
            var apiBaseUrl = configuration["Api:BaseUrl"]
                ?? throw new InvalidOperationException("Api:BaseUrl is not configured");

            var apiUri = new Uri(apiBaseUrl);

            var httpClient = services.AddHttpClient(HttpClientName, client =>
            {
                client.BaseAddress = apiUri;
                client.DefaultRequestHeaders.Add("Accept", "application/json");
                // The home page and profile widgets call the API on page views:
                // a hung API should delay a page by seconds, not HttpClient's 100.
                client.Timeout = TimeSpan.FromSeconds(10);
            });

            // Opt-in (the Api:UseLoopback / Api:LoopbackAddress settings the forum
            // itself uses): reach a same-server API over loopback.
            if (configuration.GetValue<bool>("Api:UseLoopback"))
            {
                httpClient.ConfigurePrimaryHttpMessageHandler(sp =>
                {
                    var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
                    LoopbackConnector.Apply(handler, apiUri, configuration["Api:LoopbackAddress"],
                        sp.GetRequiredService<ILoggerFactory>().CreateLogger("MvcBB.FicLibrary.ApiLoopback"));
                    return handler;
                });
            }

            services.AddScoped<IFicLibraryService, FicLibraryService>();
            services.AddScoped<IBookImageStorage, BookImageStorageService>();
            services.AddSingleton<FicLibraryRateLimiter>();
        }

        public IEnumerable<ModNavItem> GetNavItems()
        {
            yield return new ModNavItem("Fic Library", "FicLibrary", "Index", "bi-book");
        }

        public IEnumerable<ModSlotContribution> GetSlotContributions()
        {
            yield return new ModSlotContribution(CoreSlots.LayoutHead, typeof(FicLibraryStylesheetViewComponent));
            yield return new ModSlotContribution(CoreSlots.HomeRight, typeof(HomeLatestBooksViewComponent));
            yield return new ModSlotContribution(CoreSlots.ProfileSidebar, typeof(ProfileBooksViewComponent));
        }
    }
}
