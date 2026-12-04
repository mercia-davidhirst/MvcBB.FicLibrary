using System.Text.RegularExpressions;
using MvcBB.FicLibrary.Api;
using MvcBB.FicLibrary.App;
using MvcBB.Shared.Models.BBCode;

namespace MvcBB.FicLibrary.Tests;

public class SupportTests
{
    [Theory]
    [InlineData("a%b", @"%a\%b%")]
    [InlineData("under_score", @"%under\_score%")]
    [InlineData(@"back\slash", @"%back\\slash%")]
    [InlineData("[x]", @"%\[x]%")]
    [InlineData("plain", "%plain%")]
    public void LikePattern_EscapesWildcards(string input, string expected) =>
        Assert.Equal(expected, LikePattern.Contains(input));

    [Theory]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e.png", true)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e.webp", true)]
    [InlineData("../appsettings.json", false)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e.png/../x", false)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e.svg", false)]
    public void BookImageFile_AcceptsOnlyGeneratedNames(string name, bool valid) =>
        Assert.Equal(valid, Regex.IsMatch(name, BookImageFile.Pattern));

    [Fact]
    public void Access_DraftsArePrivate_PublishedChaptersArePublic()
    {
        var draft = new Book { AuthorUserId = 1, IsPublished = false };
        var published = new Book { AuthorUserId = 1, IsPublished = true };
        var draftChapter = new Chapter { IsPublished = false };
        var publishedChapter = new Chapter { IsPublished = true };

        Assert.False(FicLibraryAccess.CanViewBook(draft, 2, isAdmin: false));
        Assert.True(FicLibraryAccess.CanViewBook(draft, 1, isAdmin: false));
        Assert.True(FicLibraryAccess.CanViewBook(draft, 2, isAdmin: true));

        // A published chapter in a draft book is still hidden from readers.
        Assert.False(FicLibraryAccess.CanViewChapter(draft, publishedChapter, 2, isAdmin: false));
        Assert.True(FicLibraryAccess.CanViewChapter(published, publishedChapter, 2, isAdmin: false));
        Assert.False(FicLibraryAccess.CanViewChapter(published, draftChapter, 2, isAdmin: false));
        Assert.True(FicLibraryAccess.CanViewChapter(published, draftChapter, 1, isAdmin: false));

        Assert.False(FicLibraryAccess.CanLike(published, 1));
        Assert.True(FicLibraryAccess.CanLike(published, 2));
        Assert.False(FicLibraryAccess.CanEdit(published, 2, isAdmin: false));
        Assert.True(FicLibraryAccess.CanEdit(published, 2, isAdmin: true));
    }

    [Fact]
    public void RateLimiter_CapsCommentsPerWindow_PerMember()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var limiter = new FicLibraryRateLimiter(() => now);

        for (var i = 0; i < FicLibraryRateLimiter.MaxComments; i++)
            Assert.True(limiter.TryAcquire(FicLibraryRateLimiter.LimitedAction.Comment, 1));

        Assert.False(limiter.TryAcquire(FicLibraryRateLimiter.LimitedAction.Comment, 1));
        Assert.True(limiter.TryAcquire(FicLibraryRateLimiter.LimitedAction.Comment, 2));
        Assert.True(limiter.TryAcquire(FicLibraryRateLimiter.LimitedAction.ImageUpload, 1));

        now += FicLibraryRateLimiter.Window;
        Assert.True(limiter.TryAcquire(FicLibraryRateLimiter.LimitedAction.Comment, 1));
    }

    [Fact]
    public void Smilies_OnlyActive_InSortOrder_Encoded()
    {
        var markup = SmilieMarkup.ToDictionary(new[]
        {
            new SmilieModel { Code = ":(", Description = "Sad", ImagePath = "/s/sad.gif", IsActive = true, SortOrder = 2 },
            new SmilieModel { Code = ":)", Description = "Smile \"big\"", ImagePath = "/s/smile.gif", IsActive = true, SortOrder = 1 },
            new SmilieModel { Code = ":x", Description = "Off", ImagePath = "/s/off.gif", IsActive = false, SortOrder = 0 }
        });

        Assert.Equal(new[] { ":)", ":(" }, markup.Keys);
        Assert.Contains("alt=\"Smile &quot;big&quot;\"", markup[":)"]);
    }

    [Fact]
    public void ChapterDisplayTitle_IncludesNumberOnlyWhenThereIsOne()
    {
        Assert.Equal("Chapter 3: The Storm", new ChapterDto { Title = "The Storm", ChapterNumber = 3 }.DisplayTitle);
        Assert.Equal("Prologue", new ChapterDto { Title = "Prologue" }.DisplayTitle);
    }

    [Fact]
    public void SqlServerInstallScript_IsIdempotentAndCascadesFromBooks()
    {
        var script = FicLibraryMod.SqlServerScript;
        foreach (var table in new[] { "Books", "Chapters", "Pages", "Likes", "Comments" })
            Assert.Contains($"IF OBJECT_ID('dbo.Mod_FicLibrary_{table}') IS NULL", script);

        Assert.Equal(4, Regex.Matches(script, "ON DELETE CASCADE").Count);
        Assert.Contains("CREATE TABLE IF NOT EXISTS public.mod_ficlibrary_pages", FicLibraryMod.PostgreSqlScript);
    }
}
