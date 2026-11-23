using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MvcBB.API.InMemory;
using MvcBB.FicLibrary.Api;
using MvcBB.Shared.Models.User;
using MvcBB.Shared.Models.WordFilter;

namespace MvcBB.FicLibrary.Tests;

/// <summary>
/// The API controller wired to the in-memory provider, with three members:
/// an author, another reader, and an Administrator.
/// </summary>
internal sealed class ApiTestHarness
{
    public const int AuthorId = 10;
    public const int ReaderId = 11;
    public const int AdminId = 12;

    public InMemoryStore CoreStore { get; } = new();
    public IFicLibraryRepository Repository { get; }

    public ApiTestHarness()
    {
        CoreStore.Users.Add(new User { Id = AuthorId, Username = "Quillwright", Role = UserRole.User });
        CoreStore.Users.Add(new User { Id = ReaderId, Username = "Bookworm", Role = UserRole.User });
        CoreStore.Users.Add(new User { Id = AdminId, Username = "Keeper", Role = UserRole.Administrator });
        Repository = new InMemoryFicLibraryRepository(new FicLibraryInMemoryStore(), CoreStore);
    }

    public void AddWordFilter(string word, string replacement) =>
        CoreStore.WordFilters.Add(new WordFilterModel
        {
            Id = CoreStore.WordFilters.Count + 1,
            Word = word,
            Replacement = replacement,
            IsActive = true
        });

    public FicLibraryController As(int userId)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        if (userId == AdminId) claims.Add(new Claim(ClaimTypes.Role, "Administrator"));

        return new FicLibraryController(Repository, new InMemoryWordFilterRepository(CoreStore))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) }
            }
        };
    }

    // ---- Shortcuts that go through the controller, as a member would ----

    public Book CreateBook(string title = "The Long Road", string description = "A journey.", int authorId = AuthorId) =>
        Value(As(authorId).CreateBook(new SaveBookRequest { Title = title, Description = description }));

    public Chapter CreateChapter(int bookId, string title, int? number = null) =>
        Value(As(AuthorId).CreateChapter(bookId, new SaveChapterRequest { Title = title, ChapterNumber = number }));

    public Page CreatePage(int chapterId, string content) =>
        Value(As(AuthorId).CreatePage(chapterId, new SavePageRequest { Content = content }));

    public static T Value<T>(ActionResult<T> result) where T : class =>
        result.Value ?? (T)((ObjectResult)result.Result!).Value!;

    public static int StatusOf(IActionResult result) => result switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => throw new InvalidOperationException("Unexpected result " + result.GetType().Name)
    };

    public static int StatusOf<T>(ActionResult<T> result) =>
        result.Result == null ? 200 : StatusOf(result.Result);
}
