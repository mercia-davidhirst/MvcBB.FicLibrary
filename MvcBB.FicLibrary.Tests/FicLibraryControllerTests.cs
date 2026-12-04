using MvcBB.FicLibrary.Api;
using static MvcBB.FicLibrary.Tests.ApiTestHarness;

namespace MvcBB.FicLibrary.Tests;

public class FicLibraryControllerTests
{
    // ---- Drafts and publishing ----

    [Fact]
    public void NewBook_IsADraft_VisibleOnlyToAuthorAndAdmin()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();

        Assert.False(book.IsPublished);
        Assert.Equal(200, StatusOf(h.As(AuthorId).GetBook(book.Id)));
        Assert.Equal(200, StatusOf(h.As(AdminId).GetBook(book.Id)));
        Assert.Equal(404, StatusOf(h.As(ReaderId).GetBook(book.Id)));
        Assert.Empty(Value(h.As(ReaderId).Search()).Items);
    }

    [Fact]
    public void PublishingTheBookWithChapters_MakesEverythingReadable()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var chapter = h.CreateChapter(book.Id, "Prologue");
        h.CreatePage(chapter.Id, "It was a dark and stormy night.");

        Assert.Equal(204, StatusOf(h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true })));

        var details = Value(h.As(ReaderId).GetBook(book.Id));
        Assert.True(details.Book.IsPublished);
        Assert.Single(details.Chapters);
        var read = Value(h.As(ReaderId).GetChapter(chapter.Id));
        Assert.Equal("It was a dark and stormy night.", read.CurrentPage!.Content);
        Assert.Single(Value(h.As(ReaderId).Search()).Items);
    }

    [Fact]
    public void PublishedBook_HidesDraftChaptersFromReaders()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var published = h.CreateChapter(book.Id, "One", 1);
        var draft = h.CreateChapter(book.Id, "Two", 2);
        h.As(AuthorId).SetChapterPublished(published.Id, new SetPublishedRequest { IsPublished = true });

        var readerView = Value(h.As(ReaderId).GetBook(book.Id));
        Assert.Equal(new[] { published.Id }, readerView.Chapters.Select(c => c.Id));
        Assert.Equal(404, StatusOf(h.As(ReaderId).GetChapter(draft.Id)));

        Assert.Equal(2, Value(h.As(AuthorId).GetBook(book.Id)).Chapters.Count);
        Assert.Equal(2, Value(h.As(AdminId).GetBook(book.Id)).Chapters.Count);
        Assert.Null(Value(h.As(ReaderId).GetChapter(published.Id)).NextChapterId);
    }

    [Fact]
    public void PublishingAChapter_PublishesItsDraftBook_ButNotOtherChapters()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var one = h.CreateChapter(book.Id, "One");
        h.CreateChapter(book.Id, "Two");

        h.As(AuthorId).SetChapterPublished(one.Id, new SetPublishedRequest { IsPublished = true });

        var stored = h.Repository.GetBook(book.Id)!;
        Assert.True(stored.IsPublished);
        Assert.Equal(1, stored.PublishedChapterCount);
        Assert.Equal(2, stored.ChapterCount);
    }

    [Fact]
    public void AdminCanPublishAnotherAuthorsDraft_ButOtherMembersCannot()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var chapter = h.CreateChapter(book.Id, "One");
        var other = h.CreateChapter(book.Id, "Two");

        Assert.True(Value(h.As(AdminId).GetBook(book.Id)).Permissions.CanPublish);
        Assert.True(Value(h.As(AdminId).GetBook(book.Id)).Permissions.CanEdit);
        Assert.False(Value(h.As(AdminId).GetBook(book.Id)).Permissions.IsAuthor);

        Assert.Equal(404, StatusOf(h.As(ReaderId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true })));
        Assert.Equal(200, StatusOf(h.As(AdminId).SetChapterPublished(chapter.Id, new SetPublishedRequest { IsPublished = true })));
        Assert.True(h.Repository.GetBook(book.Id)!.IsPublished);
        Assert.Equal(1, h.Repository.GetBook(book.Id)!.PublishedChapterCount);

        Assert.Equal(204, StatusOf(h.As(AdminId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true })));
        Assert.True(h.Repository.GetChapter(other.Id)!.IsPublished);
        Assert.Equal(ApiTestHarness.AuthorId, h.Repository.GetBook(book.Id)!.AuthorUserId);
        Assert.Equal(403, StatusOf(h.As(ReaderId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = false })));
    }

    [Fact]
    public void OnlyAuthorOrAdminCanPublish_AndAdminCanMoveBackToDraft()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var chapter = h.CreateChapter(book.Id, "One");

        Assert.Equal(404, StatusOf(h.As(ReaderId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true })));
        Assert.Equal(404, StatusOf(h.As(ReaderId).SetChapterPublished(chapter.Id, new SetPublishedRequest { IsPublished = true })));

        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true });

        Assert.Equal(403, StatusOf(h.As(ReaderId).SetChapterPublished(chapter.Id, new SetPublishedRequest { IsPublished = false })));
        Assert.Equal(200, StatusOf(h.As(AdminId).SetChapterPublished(chapter.Id, new SetPublishedRequest { IsPublished = false })));
        Assert.False(h.Repository.GetChapter(chapter.Id)!.IsPublished);

        Assert.Equal(403, StatusOf(h.As(ReaderId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = false })));
        Assert.Equal(204, StatusOf(h.As(AdminId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = false })));
        Assert.Equal(404, StatusOf(h.As(ReaderId).GetBook(book.Id)));
    }

    // ---- Editing and deleting ----

    [Fact]
    public void OtherMembers_CannotEditSomeoneElsesBook_ButAdminsCan()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var chapter = h.CreateChapter(book.Id, "One");
        var page = h.CreatePage(chapter.Id, "Text");
        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true });

        var update = new SaveBookRequest { Title = "Hijacked", Description = "Mine now" };
        Assert.Equal(403, StatusOf(h.As(ReaderId).UpdateBook(book.Id, update)));
        Assert.Equal(403, StatusOf(h.As(ReaderId).CreateChapter(book.Id, new SaveChapterRequest { Title = "Mine" })));
        Assert.Equal(403, StatusOf(h.As(ReaderId).UpdatePage(page.Id, new SavePageRequest { Content = "Mine" })));
        Assert.Equal(403, StatusOf(h.As(ReaderId).CreatePage(chapter.Id, new SavePageRequest { Content = "Mine" })));
        Assert.Equal("The Long Road", h.Repository.GetBook(book.Id)!.Title);

        // An Administrator has every control the author has.
        Assert.True(StatusOf(h.As(AdminId).UpdateBook(book.Id, update)) is 200 or 204);
        Assert.Equal("Hijacked", h.Repository.GetBook(book.Id)!.Title);
        Assert.Equal(AuthorId, h.Repository.GetBook(book.Id)!.AuthorUserId);
        Assert.True(StatusOf(h.As(AdminId).CreateChapter(book.Id, new SaveChapterRequest { Title = "Added" })) is 200 or 201);
        Assert.True(StatusOf(h.As(AdminId).UpdatePage(page.Id, new SavePageRequest { Content = "Fixed" })) is 200 or 204);
        Assert.True(StatusOf(h.As(AdminId).CreatePage(chapter.Id, new SavePageRequest { Content = "More" })) is 200 or 201);
        Assert.Equal("Fixed", h.Repository.GetPage(page.Id)!.Content);
        Assert.Equal(2, h.Repository.GetChapters(book.Id).Count);
    }

    [Fact]
    public void MembersCanOnlyDeleteTheirOwn_AdminsCanDeleteAnything()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var chapter = h.CreateChapter(book.Id, "One");
        var page = h.CreatePage(chapter.Id, "Text");
        var page2 = h.CreatePage(chapter.Id, "More");
        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true });

        Assert.Equal(403, StatusOf(h.As(ReaderId).DeletePage(page.Id)));
        Assert.Equal(403, StatusOf(h.As(ReaderId).DeleteChapter(chapter.Id)));
        Assert.Equal(403, StatusOf(h.As(ReaderId).DeleteBook(book.Id)));

        Assert.Equal(200, StatusOf(h.As(AdminId).DeletePage(page.Id)));
        Assert.Null(h.Repository.GetPage(page.Id));
        Assert.Equal(200, StatusOf(h.As(AuthorId).DeletePage(page2.Id)));

        Assert.Equal(200, StatusOf(h.As(AdminId).DeleteChapter(chapter.Id)));
        Assert.Equal(200, StatusOf(h.As(AdminId).DeleteBook(book.Id)));
        Assert.Null(h.Repository.GetBook(book.Id));
    }

    [Fact]
    public void DeletingABook_RemovesEverythingInIt_AndReturnsItsImage()
    {
        var h = new ApiTestHarness();
        var image = Guid.NewGuid() + ".png";
        var book = Value(h.As(AuthorId).CreateBook(new SaveBookRequest { Title = "T", Description = "D", ImageFileName = image }));
        var chapter = h.CreateChapter(book.Id, "One");
        var page = h.CreatePage(chapter.Id, "Text");

        var result = (Microsoft.AspNetCore.Mvc.OkObjectResult)h.As(AuthorId).DeleteBook(book.Id);

        Assert.Contains(image, result.Value!.ToString());
        Assert.Null(h.Repository.GetChapter(chapter.Id));
        Assert.Null(h.Repository.GetPage(page.Id));
    }

    [Fact]
    public void ReplacingTheImage_ReturnsTheOldOneForRemoval_AndImagesCantBeShared()
    {
        var h = new ApiTestHarness();
        var first = Guid.NewGuid() + ".jpg";
        var second = Guid.NewGuid() + ".jpg";
        var book = Value(h.As(AuthorId).CreateBook(new SaveBookRequest { Title = "T", Description = "D", ImageFileName = first }));

        var result = (Microsoft.AspNetCore.Mvc.OkObjectResult)h.As(AuthorId).UpdateBook(book.Id, new SaveBookRequest { Title = "T", Description = "D", ImageFileName = second });
        Assert.Contains(first, result.Value!.ToString());

        // Someone else can't point their book at that file (and later delete it with their book).
        var conflict = h.As(ReaderId).CreateBook(new SaveBookRequest { Title = "X", Description = "Y", ImageFileName = second });
        Assert.Equal(409, StatusOf(conflict));
    }

    // ---- Word filter ----

    [Fact]
    public void WordFilter_AppliesToEveryPieceOfMemberText()
    {
        var h = new ApiTestHarness();
        h.AddWordFilter("darn", "****");

        var book = h.CreateBook("A darn good title", "A darn good description");
        var chapter = h.CreateChapter(book.Id, "Darn chapter");
        var page = h.CreatePage(chapter.Id, "Well, darn it.");
        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true });
        var comment = Value(h.As(ReaderId).AddComment(book.Id, new AddCommentRequest { Content = "Darn fine read" }));

        var stored = h.Repository.GetBook(book.Id)!;
        Assert.Equal("A **** good title", stored.Title);
        Assert.Equal("A **** good description", stored.Description);
        Assert.Equal("**** chapter", h.Repository.GetChapter(chapter.Id)!.Title);
        Assert.Equal("Well, **** it.", h.Repository.GetPage(page.Id)!.Content);
        Assert.Equal("**** fine read", comment.Content);

        h.As(AuthorId).UpdatePage(page.Id, new SavePageRequest { Content = "darn again" });
        Assert.Equal("**** again", h.Repository.GetPage(page.Id)!.Content);
    }

    // ---- Likes ----

    [Fact]
    public void AuthorCannotLikeTheirOwnBook()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true });

        Assert.Equal(400, StatusOf(h.As(AuthorId).SetLike(book.Id, new SetLikeRequest { Liked = true })));
        Assert.Equal(0, h.Repository.GetBook(book.Id)!.LikeCount);
        Assert.False(Value(h.As(AuthorId).GetBook(book.Id)).Permissions.CanLike);
    }

    [Fact]
    public void OtherMembersCanLikeAndUnlike_OncePublished()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();

        // A draft can't be seen, so it can't be liked either.
        Assert.Equal(404, StatusOf(h.As(ReaderId).SetLike(book.Id, new SetLikeRequest { Liked = true })));
        Assert.Equal(400, StatusOf(h.As(AdminId).SetLike(book.Id, new SetLikeRequest { Liked = true })));

        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true });
        h.As(ReaderId).SetLike(book.Id, new SetLikeRequest { Liked = true });
        h.As(ReaderId).SetLike(book.Id, new SetLikeRequest { Liked = true }); // repeating is harmless
        h.As(AdminId).SetLike(book.Id, new SetLikeRequest { Liked = true });
        Assert.Equal(2, h.Repository.GetBook(book.Id)!.LikeCount);
        Assert.True(Value(h.As(ReaderId).GetBook(book.Id)).LikedByCurrentUser);

        h.As(ReaderId).SetLike(book.Id, new SetLikeRequest { Liked = false });
        Assert.Equal(1, h.Repository.GetBook(book.Id)!.LikeCount);
    }

    // ---- Comments ----

    [Fact]
    public void Comments_OpenOncePublished_AndOnlyWriterOrAdminCanDelete()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        Assert.Equal(400, StatusOf(h.As(AuthorId).AddComment(book.Id, new AddCommentRequest { Content = "Too early" })));

        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true });
        var readerComment = Value(h.As(ReaderId).AddComment(book.Id, new AddCommentRequest { Content = "Loved it" }));
        var authorComment = Value(h.As(AuthorId).AddComment(book.Id, new AddCommentRequest { Content = "Thanks!" }));

        // Not even the book's author can delete a reader's comment.
        Assert.Equal(403, StatusOf(h.As(AuthorId).DeleteComment(readerComment.Id)));
        var authorView = Value(h.As(AuthorId).GetBook(book.Id));
        Assert.False(authorView.Comments.Single(c => c.Id == readerComment.Id).CanDelete);
        Assert.True(authorView.Comments.Single(c => c.Id == authorComment.Id).CanDelete);

        Assert.Equal(200, StatusOf(h.As(ReaderId).DeleteComment(readerComment.Id)));
        Assert.Equal(200, StatusOf(h.As(AdminId).DeleteComment(authorComment.Id)));
        Assert.Empty(h.Repository.GetComments(book.Id));
    }

    // ---- Search ----

    [Fact]
    public void Search_MatchesTitleOrAuthor_AsAsked()
    {
        var h = new ApiTestHarness();
        var road = h.CreateBook("The Long Road");
        var sea = h.CreateBook("Bookish Seas", authorId: ReaderId);
        foreach (var (id, author) in new[] { (road.Id, AuthorId), (sea.Id, ReaderId) })
            h.As(author).SetBookPublished(id, new SetBookPublishedRequest { IsPublished = true });

        Assert.Equal(new[] { road.Id }, Value(h.As(AdminId).Search("long road")).Items.Select(b => b.Id));
        Assert.Equal(new[] { road.Id }, Value(h.As(AdminId).Search("quill")).Items.Select(b => b.Id));

        // "book" is in one title and one username (Bookworm).
        Assert.Single(Value(h.As(AdminId).Search("book", BookSearchField.Title)).Items);
        Assert.Equal(sea.Id, Value(h.As(AdminId).Search("worm", BookSearchField.Author)).Items.Single().Id);
        Assert.Empty(Value(h.As(AdminId).Search("worm", BookSearchField.Title)).Items);

        Assert.Equal(sea.Id, Value(h.As(AuthorId).Search(authorId: ReaderId)).Items.Single().Id);
    }

    [Fact]
    public void Mine_IncludesDrafts_OnlyForTheAuthor()
    {
        var h = new ApiTestHarness();
        h.CreateBook("Draft one");
        h.CreateBook("Someone else's", authorId: ReaderId);

        var mine = Value(h.As(AuthorId).Mine());
        Assert.Equal("Draft one", Assert.Single(mine).Title);
    }

    // ---- Ordering and pages ----

    [Fact]
    public void Chapters_CanBeReordered_AndOptionallyNumbered()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var one = h.CreateChapter(book.Id, "One", 1);
        var prologue = h.CreateChapter(book.Id, "Prologue");

        h.As(AuthorId).MoveChapter(prologue.Id, new MoveRequest { Direction = -1 });
        h.As(AuthorId).MoveChapter(prologue.Id, new MoveRequest { Direction = -1 }); // already first: no-op

        var order = h.Repository.GetChapters(book.Id);
        Assert.Equal(new[] { prologue.Id, one.Id }, order.Select(c => c.Id));
        Assert.Null(order[0].ChapterNumber);
        Assert.Equal(1, order[1].ChapterNumber);

        Assert.Equal(404, StatusOf(h.As(ReaderId).MoveChapter(one.Id,new MoveRequest { Direction = -1 })));
        Assert.Equal(204, StatusOf(h.As(AdminId).MoveChapter(prologue.Id, new MoveRequest { Direction = 1 })));
        Assert.Equal(new[] { one.Id, prologue.Id }, h.Repository.GetChapters(book.Id).Select(c => c.Id));
    }

    [Fact]
    public void ChapterReading_ServesOnePageAtATime_WithNeighbours()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var one = h.CreateChapter(book.Id, "One");
        var two = h.CreateChapter(book.Id, "Two");
        h.CreatePage(one.Id, "Page A");
        var b = h.CreatePage(one.Id, "Page B");
        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true });

        var second = Value(h.As(ReaderId).GetChapter(one.Id, page: 2));
        Assert.Equal(2, second.CurrentPageNumber);
        Assert.Equal("Page B", second.CurrentPage!.Content);
        Assert.All(second.Pages, p => Assert.Equal(string.Empty, p.Content));
        Assert.Equal(two.Id, second.NextChapterId);
        Assert.Null(second.PreviousChapterId);

        // Out of range clamps to the last page.
        Assert.Equal(2, Value(h.As(ReaderId).GetChapter(one.Id, page: 99)).CurrentPageNumber);

        h.As(AuthorId).MovePage(b.Id, new MoveRequest { Direction = -1 });
        Assert.Equal("Page B", Value(h.As(ReaderId).GetChapter(one.Id, page: 1)).CurrentPage!.Content);
    }

    [Fact]
    public void EmptyText_IsRejected()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        var chapter = h.CreateChapter(book.Id, "One");

        Assert.Equal(400, StatusOf(h.As(AuthorId).CreatePage(chapter.Id, new SavePageRequest { Content = "   " })));
        Assert.Equal(400, StatusOf(h.As(AuthorId).CreateChapter(book.Id, new SaveChapterRequest { Title = "  " })));
        Assert.Equal(400, StatusOf(h.As(AuthorId).CreateBook(new SaveBookRequest { Title = " ", Description = "D" })));
    }

    // ---- Administrator's list of other authors' drafts ----

    [Fact]
    public void OthersDrafts_AdminSeesOnlyOtherMembersDrafts()
    {
        var h = new ApiTestHarness();
        var authorDraft = h.CreateBook("Author draft");
        var readerDraft = h.CreateBook("Reader draft", authorId: ReaderId);
        var adminDraft = h.CreateBook("Admin draft", authorId: AdminId);
        var published = h.CreateBook("Published", authorId: ReaderId);
        h.As(ReaderId).SetBookPublished(published.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true });
        h.CreateChapter(authorDraft.Id, "One", 1);

        var result = Value(h.As(AdminId).OthersDrafts());

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(new[] { readerDraft.Id, authorDraft.Id }, result.Items.Select(b => b.Id));
        Assert.DoesNotContain(result.Items, b => b.Id == adminDraft.Id || b.Id == published.Id);
        Assert.Equal("Quillwright", result.Items.Single(b => b.Id == authorDraft.Id).AuthorUsername);
        Assert.Equal(1, result.Items.Single(b => b.Id == authorDraft.Id).ChapterCount);
    }

    [Fact]
    public void OthersDrafts_IsAdminOnly()
    {
        var h = new ApiTestHarness();
        h.CreateBook();

        Assert.Equal(403, StatusOf(h.As(AuthorId).OthersDrafts()));
        Assert.Equal(403, StatusOf(h.As(ReaderId).OthersDrafts()));
        Assert.Equal(200, StatusOf(h.As(AdminId).OthersDrafts()));
    }

    [Fact]
    public void OthersDrafts_ArePaged()
    {
        var h = new ApiTestHarness();
        for (var i = 1; i <= 5; i++) h.CreateBook("Draft " + i);

        var second = Value(h.As(AdminId).OthersDrafts(page: 2, pageSize: 2));

        Assert.Equal(5, second.TotalCount);
        Assert.Equal(2, second.Items.Count);
        Assert.Equal(2, second.Page);
        Assert.Single(Value(h.As(AdminId).OthersDrafts(page: 3, pageSize: 2)).Items);
    }

    [Fact]
    public void OthersDrafts_DropsABookOnceItIsPublished()
    {
        var h = new ApiTestHarness();
        var book = h.CreateBook();
        Assert.Single(Value(h.As(AdminId).OthersDrafts()).Items);

        h.As(AuthorId).SetBookPublished(book.Id, new SetBookPublishedRequest { IsPublished = true, IncludeChapters = true });

        Assert.Empty(Value(h.As(AdminId).OthersDrafts()).Items);
    }

    [Fact]
    public void UnknownIds_AreNotFound()
    {
        var h = new ApiTestHarness();
        Assert.Equal(404, StatusOf(h.As(AdminId).GetBook(999)));
        Assert.Equal(404, StatusOf(h.As(AdminId).GetChapter(999)));
        Assert.Equal(404, StatusOf(h.As(AdminId).GetPage(999)));
        Assert.Equal(404, StatusOf(h.As(AdminId).DeleteComment(999)));
    }
}
