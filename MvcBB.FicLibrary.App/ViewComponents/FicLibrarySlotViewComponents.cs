using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MvcBB.ModKit;

namespace MvcBB.FicLibrary.App.ViewComponents
{
    // View components this mod renders into core's view slots (see
    // FicLibraryAppMod.GetSlotContributions). Core only invokes them while the
    // mod is enabled. The library is for signed-in members only, so guests
    // never get any output. Views use explicit paths under Views/FicLibrary/
    // so they can't collide with another assembly's views.

    /// <summary>layout.head: the mod's stylesheet, served from the DLL at /_mods/ficlibrary/.</summary>
    public class FicLibraryStylesheetViewComponent : ViewComponent
    {
        public IViewComponentResult Invoke(PageSlotContext context) =>
            context.ViewerIsSignedIn
                ? View("~/Views/FicLibrary/Slots/Stylesheet.cshtml")
                : Content(string.Empty);
    }

    /// <summary>home.right: the latest published books.</summary>
    public class HomeLatestBooksViewComponent : ViewComponent
    {
        public const int Count = 5;
        private const string CacheKey = "mods:ficlibrary:home-latest";
        private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

        private readonly IFicLibraryService _service;
        private readonly IMemoryCache _cache;
        private readonly ILogger<HomeLatestBooksViewComponent> _logger;

        public HomeLatestBooksViewComponent(IFicLibraryService service, IMemoryCache cache, ILogger<HomeLatestBooksViewComponent> logger)
        {
            _service = service;
            _cache = cache;
            _logger = logger;
        }

        public async Task<IViewComponentResult> InvokeAsync(PageSlotContext context)
        {
            if (!context.ViewerIsSignedIn)
                return Content(string.Empty);

            // Published books look the same to every signed-in member, so one
            // cached list serves everyone for a minute.
            if (!_cache.TryGetValue(CacheKey, out List<BookDto>? books) || books == null)
            {
                try
                {
                    books = (await _service.SearchAsync(null, BookSearchField.TitleOrAuthor, null, 1, Count)).Items;
                    _cache.Set(CacheKey, books, CacheDuration);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FicLibraryServiceException)
                {
                    _logger.LogWarning(ex, "Fic Library: couldn't load the latest books for the home page.");
                    return Content(string.Empty);
                }
            }

            return View("~/Views/FicLibrary/Slots/HomeLatest.cshtml", books);
        }
    }

    /// <summary>profile.sidebar: "N books in the Fic Library", linking to that member's published books.</summary>
    public class ProfileBooksViewComponent : ViewComponent
    {
        private const string CacheKeyPrefix = "mods:ficlibrary:profile-count:";
        private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

        private readonly IFicLibraryService _service;
        private readonly IMemoryCache _cache;
        private readonly ILogger<ProfileBooksViewComponent> _logger;

        public ProfileBooksViewComponent(IFicLibraryService service, IMemoryCache cache, ILogger<ProfileBooksViewComponent> logger)
        {
            _service = service;
            _cache = cache;
            _logger = logger;
        }

        public async Task<IViewComponentResult> InvokeAsync(UserSlotContext context)
        {
            if (!context.ViewerIsSignedIn
                || !int.TryParse(context.UserId, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
                || userId <= 0)
            {
                return Content(string.Empty);
            }

            if (!_cache.TryGetValue(CacheKeyPrefix + userId, out int count))
            {
                try
                {
                    count = (await _service.SearchAsync(null, BookSearchField.TitleOrAuthor, userId, 1, 1)).TotalCount;
                    _cache.Set(CacheKeyPrefix + userId, count, CacheDuration);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FicLibraryServiceException)
                {
                    _logger.LogWarning(ex, "Fic Library: couldn't count a member's books for their profile.");
                    return Content(string.Empty);
                }
            }

            return count == 0
                ? Content(string.Empty)
                : View("~/Views/FicLibrary/Slots/Profile.cshtml", new ProfileBooksModel(userId, count));
        }
    }

    public sealed record ProfileBooksModel(int UserId, int Count);
}
