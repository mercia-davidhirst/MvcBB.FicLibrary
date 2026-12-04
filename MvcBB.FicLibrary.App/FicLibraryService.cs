using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MvcBB.Shared.Models.BBCode;

namespace MvcBB.FicLibrary.App
{
    public class FicLibraryService : IFicLibraryService
    {
        private const string Base = "api/mods/ficlibrary/";
        private const string SmiliesCacheKey = "mods:ficlibrary:smilies";
        private static readonly TimeSpan SmiliesCacheDuration = TimeSpan.FromMinutes(5);
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        private readonly HttpClient _httpClient;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IMemoryCache _cache;
        private readonly ILogger<FicLibraryService> _logger;

        public FicLibraryService(IHttpClientFactory httpClientFactory, IHttpContextAccessor httpContextAccessor,
            IMemoryCache cache, ILogger<FicLibraryService> logger)
        {
            _httpClient = httpClientFactory.CreateClient(FicLibraryAppMod.HttpClientName);
            _httpContextAccessor = httpContextAccessor;
            _cache = cache;
            _logger = logger;
        }

        // ---- Books ----

        public async Task<PagedBooksDto> SearchAsync(string? query, BookSearchField by, int? authorId, int page, int pageSize)
        {
            var url = new StringBuilder(Base).Append("books?page=").Append(page.ToString(CultureInfo.InvariantCulture))
                .Append("&pageSize=").Append(pageSize.ToString(CultureInfo.InvariantCulture))
                .Append("&by=").Append(((int)by).ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(query)) url.Append("&q=").Append(Uri.EscapeDataString(query.Trim()));
            if (authorId is int id) url.Append("&authorId=").Append(id.ToString(CultureInfo.InvariantCulture));

            return await GetAsync<PagedBooksDto>(url.ToString()) ?? new PagedBooksDto();
        }

        public async Task<IReadOnlyList<BookDto>> GetMyBooksAsync() =>
            await GetAsync<List<BookDto>>(Base + "books/mine") ?? new List<BookDto>();

        public async Task<PagedBooksDto> GetOthersDraftsAsync(int page, int pageSize) =>
            await GetAsync<PagedBooksDto>($"{Base}books/drafts?page={page.ToString(CultureInfo.InvariantCulture)}&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}")
                ?? new PagedBooksDto();

        public Task<BookDetailsDto?> GetBookAsync(int id) => GetAsync<BookDetailsDto>($"{Base}books/{id}");

        public async Task<BookDto> CreateBookAsync(string title, string description, string? imageFileName) =>
            (await SendAsync<BookDto>(HttpMethod.Post, Base + "books", new { title, description, imageFileName }))!;

        public async Task<string?> UpdateBookAsync(int id, string title, string description, string? imageFileName)
        {
            var result = await SendAsync<JsonElement>(HttpMethod.Put, $"{Base}books/{id}", new { title, description, imageFileName });
            return ReadString(result, "removedImageFileName");
        }

        public Task SetBookPublishedAsync(int id, bool isPublished, bool includeChapters) =>
            SendAsync<JsonElement>(HttpMethod.Put, $"{Base}books/{id}/published", new { isPublished, includeChapters });

        public async Task<string?> DeleteBookAsync(int id) =>
            ReadString(await SendAsync<JsonElement>(HttpMethod.Delete, $"{Base}books/{id}", null), "removedImageFileName");

        // ---- Chapters ----

        public Task<ChapterDetailsDto?> GetChapterAsync(int id, int page) =>
            GetAsync<ChapterDetailsDto>($"{Base}chapters/{id}?page={page.ToString(CultureInfo.InvariantCulture)}");

        public async Task<ChapterDto> CreateChapterAsync(int bookId, string title, int? chapterNumber) =>
            (await SendAsync<ChapterDto>(HttpMethod.Post, $"{Base}books/{bookId}/chapters", new { title, chapterNumber }))!;

        public Task UpdateChapterAsync(int id, string title, int? chapterNumber) =>
            SendAsync<JsonElement>(HttpMethod.Put, $"{Base}chapters/{id}", new { title, chapterNumber });

        public async Task<bool> SetChapterPublishedAsync(int id, bool isPublished)
        {
            var result = await SendAsync<JsonElement>(HttpMethod.Put, $"{Base}chapters/{id}/published", new { isPublished });
            return result.ValueKind == JsonValueKind.Object
                   && result.TryGetProperty("bookPublished", out var value)
                   && value.ValueKind == JsonValueKind.True;
        }

        public Task MoveChapterAsync(int id, int direction) =>
            SendAsync<JsonElement>(HttpMethod.Post, $"{Base}chapters/{id}/move", new { direction });

        public async Task<int> DeleteChapterAsync(int id) =>
            ReadInt(await SendAsync<JsonElement>(HttpMethod.Delete, $"{Base}chapters/{id}", null), "bookId");

        // ---- Pages ----

        public Task<PageDto?> GetPageAsync(int id) => GetAsync<PageDto>($"{Base}pages/{id}");

        public async Task<PageDto> CreatePageAsync(int chapterId, string content) =>
            (await SendAsync<PageDto>(HttpMethod.Post, $"{Base}chapters/{chapterId}/pages", new { content }))!;

        public Task UpdatePageAsync(int id, string content) =>
            SendAsync<JsonElement>(HttpMethod.Put, $"{Base}pages/{id}", new { content });

        public Task MovePageAsync(int id, int direction) =>
            SendAsync<JsonElement>(HttpMethod.Post, $"{Base}pages/{id}/move", new { direction });

        public async Task<int> DeletePageAsync(int id) =>
            ReadInt(await SendAsync<JsonElement>(HttpMethod.Delete, $"{Base}pages/{id}", null), "chapterId");

        // ---- Likes and comments ----

        public Task SetLikeAsync(int bookId, bool liked) =>
            SendAsync<JsonElement>(HttpMethod.Put, $"{Base}books/{bookId}/like", new { liked });

        public Task AddCommentAsync(int bookId, string content) =>
            SendAsync<JsonElement>(HttpMethod.Post, $"{Base}books/{bookId}/comments", new { content });

        public async Task<int> DeleteCommentAsync(int id) =>
            ReadInt(await SendAsync<JsonElement>(HttpMethod.Delete, $"{Base}comments/{id}", null), "bookId");

        // ---- Smilies (core) ----

        public async Task<Dictionary<string, string>> GetSmiliesAsync()
        {
            if (_cache.TryGetValue(SmiliesCacheKey, out Dictionary<string, string>? cached) && cached != null)
                return cached;

            try
            {
                // Core's own read-only smilie list, the same one its post editor uses.
                var response = await _httpClient.GetAsync("api/bbcode/smilies");
                response.EnsureSuccessStatusCode();
                var smilies = await DeserializeAsync<List<SmilieModel>>(response) ?? new List<SmilieModel>();
                var result = SmilieMarkup.ToDictionary(smilies);
                _cache.Set(SmiliesCacheKey, result, SmiliesCacheDuration);
                return result;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "Fic Library: couldn't load smilies, so they show as plain text.");
                return new Dictionary<string, string>();
            }
        }

        // ---- Plumbing ----

        private async Task<T?> GetAsync<T>(string url)
        {
            Authorize();
            var response = await _httpClient.GetAsync(url);
            if (response.StatusCode == HttpStatusCode.NotFound) return default;
            await EnsureSuccessAsync(response);
            return await DeserializeAsync<T>(response);
        }

        private async Task<T?> SendAsync<T>(HttpMethod method, string url, object? payload)
        {
            Authorize();
            var request = new HttpRequestMessage(method, url);
            if (payload != null)
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var response = await _httpClient.SendAsync(request);
            await EnsureSuccessAsync(response);
            return await DeserializeAsync<T>(response);
        }

        private void Authorize()
        {
            var token = _httpContextAccessor.HttpContext?.User.FindFirst("api_token")?.Value
                ?? throw new FicLibraryServiceException("Your session has expired. Please log in again.");
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        private static string? ReadString(JsonElement element, string property) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        private static int ReadInt(JsonElement element, string property) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
                ? value.GetInt32()
                : 0;

        private static async Task<T?> DeserializeAsync<T>(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(body)) return default;
            return JsonSerializer.Deserialize<T>(body, JsonOptions);
        }

        internal static async Task EnsureSuccessAsync(HttpResponseMessage response)
        {
            if (response.IsSuccessStatusCode) return;

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new FicLibraryServiceException("Your session has expired. Please log in again.");

            var body = await response.Content.ReadAsStringAsync();
            string? message = null;
            try
            {
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                        message = m.GetString();
                    // Model validation failure: ValidationProblemDetails with an "errors" map.
                    else if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                        message = errors.EnumerateObject().SelectMany(e => e.Value.EnumerateArray()).Select(v => v.GetString()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
                }
            }
            catch (JsonException)
            {
                // Not a JSON error body - fall through to the generic messages below.
            }

            throw response.StatusCode switch
            {
                HttpStatusCode.NotFound => new FicLibraryServiceException(message ?? "That couldn't be found. It may have been deleted.", notFound: true),
                HttpStatusCode.Forbidden => new FicLibraryServiceException(message ?? "You don't have permission to do that."),
                _ when message != null => new FicLibraryServiceException(message),
                _ => new FicLibraryServiceException("The Fic Library couldn't do that just now. Please try again.")
            };
        }
    }

    internal static class SmilieMarkup
    {
        /// <summary>Same shape as core's IMvcBBCodeService.GetAvailableSmiliesAsync: code to encoded image markup.</summary>
        public static Dictionary<string, string> ToDictionary(IEnumerable<SmilieModel> smilies)
        {
            var result = new Dictionary<string, string>();
            foreach (var s in smilies.Where(s => s.IsActive && !string.IsNullOrEmpty(s.Code)).OrderBy(s => s.SortOrder))
            {
                result.TryAdd(s.Code,
                    $"<img src=\"{WebUtility.HtmlEncode(s.ImagePath)}\" alt=\"{WebUtility.HtmlEncode(s.Description)}\" class=\"smilie\" />");
            }
            return result;
        }
    }
}
