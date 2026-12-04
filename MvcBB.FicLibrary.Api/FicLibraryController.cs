using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MvcBB.ModKit;
using MvcBB.Shared.Interfaces;
using MvcBB.Shared.Services;

namespace MvcBB.FicLibrary.Api
{
    /// <summary>
    /// The library's HTTP endpoints. Every endpoint requires a signed-in member;
    /// who may see or change what is decided by <see cref="FicLibraryAccess"/>.
    /// A draft the viewer may not see answers 404, the same as one that doesn't
    /// exist, so drafts can't be discovered by trying ids.
    ///
    /// Core's word filter is applied to every piece of member-written text
    /// (titles, descriptions, pages, comments) before it's saved, the same way
    /// core filters posts, so stored data is already clean.
    /// </summary>
    [Mod(FicLibraryMod.ModId)]
    [ApiController]
    [Route("api/mods/ficlibrary")]
    [Authorize]
    public class FicLibraryController : ControllerBase
    {
        public const int DefaultPageSize = 20;
        public const int MaxPageSize = 50;
        private const int MaxPage = 100_000;

        private readonly IFicLibraryRepository _repository;
        private readonly IWordFilterRepository _wordFilters;

        public FicLibraryController(IFicLibraryRepository repository, IWordFilterRepository wordFilters)
        {
            _repository = repository;
            _wordFilters = wordFilters;
        }

        // ================= Books =================

        /// <summary>Published books, most recently updated first, optionally searched or limited to one author.</summary>
        [HttpGet("books")]
        public ActionResult<PagedBooks> Search(string? q = null, BookSearchField by = BookSearchField.TitleOrAuthor,
            int? authorId = null, int page = 1, int pageSize = DefaultPageSize)
        {
            if (q != null && q.Length > FicLibraryLimits.TitleLength)
                q = q[..FicLibraryLimits.TitleLength];
            if (!Enum.IsDefined(by)) by = BookSearchField.TitleOrAuthor;

            return Ok(_repository.SearchPublished(q, by, authorId is > 0 ? authorId : null,
                Math.Clamp(page, 1, MaxPage), Math.Clamp(pageSize, 1, MaxPageSize)));
        }

        /// <summary>The signed-in member's own books, drafts included.</summary>
        [HttpGet("books/mine")]
        public ActionResult<IEnumerable<Book>> Mine()
        {
            if (Viewer is not (int userId, _)) return Unauthorized();
            return Ok(_repository.GetByAuthor(userId));
        }

        /// <summary>Other authors' draft books, for Administrators only (their own drafts are in "mine").</summary>
        [HttpGet("books/drafts")]
        public ActionResult<PagedBooks> OthersDrafts(int page = 1, int pageSize = DefaultPageSize)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!FicLibraryAccess.CanListOthersDrafts(isAdmin)) return NotYours("list other members' drafts");

            return Ok(_repository.GetOthersDrafts(userId, Math.Clamp(page, 1, MaxPage), Math.Clamp(pageSize, 1, MaxPageSize)));
        }

        [HttpGet("books/{id:int}")]
        public ActionResult<BookDetails> GetBook(int id)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            var book = _repository.GetBook(id);
            if (book == null || !FicLibraryAccess.CanViewBook(book, userId, isAdmin)) return BookNotFound();

            var comments = _repository.GetComments(id);
            foreach (var comment in comments)
                comment.CanDelete = FicLibraryAccess.CanDeleteComment(comment, userId, isAdmin);

            return Ok(new BookDetails
            {
                Book = book,
                Chapters = _repository.GetChapters(id).Where(c => FicLibraryAccess.CanViewChapter(book, c, userId, isAdmin)).ToList(),
                Comments = comments,
                LikedByCurrentUser = _repository.HasLiked(id, userId),
                Permissions = FicLibraryAccess.For(book, userId, isAdmin)
            });
        }

        /// <summary>Creates a book as a draft, visible only to its author and Administrators.</summary>
        [HttpPost("books")]
        public ActionResult<Book> CreateBook(SaveBookRequest request)
        {
            if (Viewer is not (int userId, _)) return Unauthorized();

            var title = Filter(request.Title, FicLibraryLimits.TitleLength);
            var description = Filter(request.Description, FicLibraryLimits.DescriptionLength);
            if (title.Length == 0) return BadRequest(new { message = "Please give the book a title." });
            if (description.Length == 0) return BadRequest(new { message = "Please give the book a description." });
            if (request.ImageFileName != null && _repository.ImageInUse(request.ImageFileName, null))
                return Conflict(new { message = "That image file is already in use." });

            var created = _repository.AddBook(new Book
            {
                AuthorUserId = userId,
                Title = title,
                Description = description,
                ImageFileName = request.ImageFileName
            });
            return CreatedAtAction(nameof(GetBook), new { id = created.Id }, created);
        }

        /// <summary>
        /// Replaces the book's title, description and image (author only).
        /// Returns the image file the book no longer uses, if any, so the App
        /// can remove it from disk.
        /// </summary>
        [HttpPut("books/{id:int}")]
        public IActionResult UpdateBook(int id, SaveBookRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            var book = _repository.GetBook(id);
            if (book == null || !FicLibraryAccess.CanViewBook(book, userId, isAdmin)) return BookNotFound();
            if (!FicLibraryAccess.CanEdit(book, userId, isAdmin)) return NotYours("edit this book");

            var title = Filter(request.Title, FicLibraryLimits.TitleLength);
            var description = Filter(request.Description, FicLibraryLimits.DescriptionLength);
            if (title.Length == 0) return BadRequest(new { message = "Please give the book a title." });
            if (description.Length == 0) return BadRequest(new { message = "Please give the book a description." });
            if (request.ImageFileName != null && _repository.ImageInUse(request.ImageFileName, id))
                return Conflict(new { message = "That image file is already in use." });

            book.Title = title;
            book.Description = description;
            var previousImage = book.ImageFileName;
            book.ImageFileName = request.ImageFileName;
            _repository.UpdateBook(book);

            var removedImage = previousImage != null && previousImage != request.ImageFileName ? previousImage : null;
            return Ok(new { removedImageFileName = removedImage });
        }

        /// <summary>
        /// Publishes the book (author only), optionally with all its draft
        /// chapters, or returns it to draft (author or Administrator).
        /// </summary>
        [HttpPut("books/{id:int}/published")]
        public IActionResult SetBookPublished(int id, SetBookPublishedRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            var book = _repository.GetBook(id);
            if (book == null || !FicLibraryAccess.CanViewBook(book, userId, isAdmin)) return BookNotFound();

            if (request.IsPublished && !FicLibraryAccess.CanPublish(book, userId, isAdmin)) return NotYours("publish this book");
            if (!request.IsPublished && !FicLibraryAccess.CanUnpublish(book, userId, isAdmin)) return NotYours("unpublish this book");

            _repository.SetBookPublished(id, request.IsPublished, request.IsPublished && request.IncludeChapters);
            return NoContent();
        }

        /// <summary>Deletes the book and everything in it (author or Administrator). Returns its image file for removal.</summary>
        [HttpDelete("books/{id:int}")]
        public IActionResult DeleteBook(int id)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            var book = _repository.GetBook(id);
            if (book == null || !FicLibraryAccess.CanViewBook(book, userId, isAdmin)) return BookNotFound();
            if (!FicLibraryAccess.CanDelete(book, userId, isAdmin)) return NotYours("delete this book");

            _repository.DeleteBook(id);
            return Ok(new { removedImageFileName = book.ImageFileName });
        }

        // ================= Chapters =================

        /// <summary>
        /// A chapter with its page list and one page's content (1-based
        /// <paramref name="page"/>, clamped to the pages there are), plus the
        /// neighbouring chapters this viewer can see.
        /// </summary>
        [HttpGet("chapters/{id:int}")]
        public ActionResult<ChapterDetails> GetChapter(int id, int page = 1)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadChapter(id, userId, isAdmin, out var book, out var chapter)) return ChapterNotFound();

            var pages = _repository.GetPages(id);
            var pageNumber = pages.Count == 0 ? 0 : Math.Clamp(page, 1, pages.Count);
            var current = pageNumber == 0 ? null : _repository.GetPage(pages[pageNumber - 1].Id);

            var visibleChapters = _repository.GetChapters(book.Id)
                .Where(c => FicLibraryAccess.CanViewChapter(book, c, userId, isAdmin)).ToList();
            var index = visibleChapters.FindIndex(c => c.Id == id);

            return Ok(new ChapterDetails
            {
                Book = book,
                Chapter = chapter,
                Pages = pages,
                CurrentPage = current,
                CurrentPageNumber = current == null ? 0 : pageNumber,
                PreviousChapterId = index > 0 ? visibleChapters[index - 1].Id : null,
                NextChapterId = index >= 0 && index < visibleChapters.Count - 1 ? visibleChapters[index + 1].Id : null,
                Permissions = FicLibraryAccess.For(book, userId, isAdmin)
            });
        }

        /// <summary>Adds a draft chapter at the end of the book (author only).</summary>
        [HttpPost("books/{bookId:int}/chapters")]
        public ActionResult<Chapter> CreateChapter(int bookId, SaveChapterRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            var book = _repository.GetBook(bookId);
            if (book == null || !FicLibraryAccess.CanViewBook(book, userId, isAdmin)) return BookNotFound();
            if (!FicLibraryAccess.CanEdit(book, userId, isAdmin)) return NotYours("add chapters to this book");

            var title = Filter(request.Title, FicLibraryLimits.TitleLength);
            if (title.Length == 0) return BadRequest(new { message = "Please give the chapter a title." });

            var created = _repository.AddChapter(new Chapter { BookId = bookId, Title = title, ChapterNumber = request.ChapterNumber });
            return CreatedAtAction(nameof(GetChapter), new { id = created.Id }, created);
        }

        [HttpPut("chapters/{id:int}")]
        public IActionResult UpdateChapter(int id, SaveChapterRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadChapter(id, userId, isAdmin, out var book, out var chapter)) return ChapterNotFound();
            if (!FicLibraryAccess.CanEdit(book, userId, isAdmin)) return NotYours("edit this chapter");

            var title = Filter(request.Title, FicLibraryLimits.TitleLength);
            if (title.Length == 0) return BadRequest(new { message = "Please give the chapter a title." });

            chapter.Title = title;
            chapter.ChapterNumber = request.ChapterNumber;
            _repository.UpdateChapter(chapter);
            TouchIfVisible(book, chapter);
            return NoContent();
        }

        /// <summary>
        /// Publishes a chapter (author only) or returns it to draft (author or
        /// Administrator). Publishing a chapter of a draft book publishes the
        /// book too (its other chapters stay as they are), since a published
        /// chapter is meant to be read.
        /// </summary>
        [HttpPut("chapters/{id:int}/published")]
        public IActionResult SetChapterPublished(int id, SetPublishedRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadChapter(id, userId, isAdmin, out var book, out _)) return ChapterNotFound();

            if (request.IsPublished)
            {
                if (!FicLibraryAccess.CanPublish(book, userId, isAdmin)) return NotYours("publish this chapter");
                _repository.SetChapterPublished(id, true);
                if (book.IsPublished)
                    _repository.TouchBook(book.Id);
                else
                    _repository.SetBookPublished(book.Id, true, includeChapters: false);
                return Ok(new { bookPublished = !book.IsPublished });
            }

            if (!FicLibraryAccess.CanUnpublish(book, userId, isAdmin)) return NotYours("unpublish this chapter");
            _repository.SetChapterPublished(id, false);
            return Ok(new { bookPublished = false });
        }

        [HttpPost("chapters/{id:int}/move")]
        public IActionResult MoveChapter(int id, MoveRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadChapter(id, userId, isAdmin, out var book, out _)) return ChapterNotFound();
            if (!FicLibraryAccess.CanEdit(book, userId, isAdmin)) return NotYours("reorder this book");

            _repository.MoveChapter(id, request.Direction);
            return NoContent();
        }

        /// <summary>Deletes a chapter and its pages (author or Administrator).</summary>
        [HttpDelete("chapters/{id:int}")]
        public IActionResult DeleteChapter(int id)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadChapter(id, userId, isAdmin, out var book, out _)) return ChapterNotFound();
            if (!FicLibraryAccess.CanDelete(book, userId, isAdmin)) return NotYours("delete this chapter");

            _repository.DeleteChapter(id);
            return Ok(new { bookId = book.Id });
        }

        // ================= Pages =================

        /// <summary>A single page with its content, for the edit form.</summary>
        [HttpGet("pages/{id:int}")]
        public ActionResult<Page> GetPage(int id)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadPage(id, userId, isAdmin, out _, out _, out var page)) return PageNotFound();
            return Ok(page);
        }

        /// <summary>Adds a page at the end of the chapter (author only).</summary>
        [HttpPost("chapters/{chapterId:int}/pages")]
        public ActionResult<Page> CreatePage(int chapterId, SavePageRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadChapter(chapterId, userId, isAdmin, out var book, out var chapter)) return ChapterNotFound();
            if (!FicLibraryAccess.CanEdit(book, userId, isAdmin)) return NotYours("add pages to this chapter");

            var content = Filter(request.Content, int.MaxValue);
            if (content.Trim().Length == 0) return BadRequest(new { message = "The page is empty." });

            var created = _repository.AddPage(new Page { ChapterId = chapterId, Content = content });
            TouchIfVisible(book, chapter);
            return CreatedAtAction(nameof(GetPage), new { id = created.Id }, created);
        }

        [HttpPut("pages/{id:int}")]
        public IActionResult UpdatePage(int id, SavePageRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadPage(id, userId, isAdmin, out var book, out var chapter, out var page)) return PageNotFound();
            if (!FicLibraryAccess.CanEdit(book, userId, isAdmin)) return NotYours("edit this page");

            var content = Filter(request.Content, int.MaxValue);
            if (content.Trim().Length == 0) return BadRequest(new { message = "The page is empty." });

            page.Content = content;
            _repository.UpdatePage(page);
            TouchIfVisible(book, chapter);
            return NoContent();
        }

        [HttpPost("pages/{id:int}/move")]
        public IActionResult MovePage(int id, MoveRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadPage(id, userId, isAdmin, out var book, out _, out _)) return PageNotFound();
            if (!FicLibraryAccess.CanEdit(book, userId, isAdmin)) return NotYours("reorder this chapter");

            _repository.MovePage(id, request.Direction);
            return NoContent();
        }

        /// <summary>Deletes a page (author or Administrator).</summary>
        [HttpDelete("pages/{id:int}")]
        public IActionResult DeletePage(int id)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            if (!TryLoadPage(id, userId, isAdmin, out var book, out var chapter, out _)) return PageNotFound();
            if (!FicLibraryAccess.CanDelete(book, userId, isAdmin)) return NotYours("delete this page");

            _repository.DeletePage(id);
            return Ok(new { chapterId = chapter.Id });
        }

        // ================= Likes and comments =================

        /// <summary>Likes or unlikes a published book. Authors can't like their own.</summary>
        [HttpPut("books/{id:int}/like")]
        public IActionResult SetLike(int id, SetLikeRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            var book = _repository.GetBook(id);
            if (book == null || !FicLibraryAccess.CanViewBook(book, userId, isAdmin)) return BookNotFound();
            if (FicLibraryAccess.IsAuthor(book, userId))
                return BadRequest(new { message = "You can't like your own book." });
            if (!FicLibraryAccess.CanLike(book, userId))
                return BadRequest(new { message = "Only published books can be liked." });

            _repository.SetLike(id, userId, request.Liked);
            var updated = _repository.GetBook(id);
            return Ok(new { liked = request.Liked, likeCount = updated?.LikeCount ?? 0 });
        }

        [HttpPost("books/{id:int}/comments")]
        public ActionResult<BookComment> AddComment(int id, AddCommentRequest request)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            var book = _repository.GetBook(id);
            if (book == null || !FicLibraryAccess.CanViewBook(book, userId, isAdmin)) return BookNotFound();
            if (!FicLibraryAccess.CanComment(book))
                return BadRequest(new { message = "Comments open once the book is published." });

            var content = Filter(request.Content, FicLibraryLimits.CommentLength);
            if (content.Trim().Length == 0) return BadRequest(new { message = "The comment is empty." });

            var created = _repository.AddComment(new BookComment { BookId = id, UserId = userId, Content = content });
            created.CanDelete = true;
            return Ok(created);
        }

        /// <summary>Deletes a comment (its writer or an Administrator).</summary>
        [HttpDelete("comments/{id:int}")]
        public IActionResult DeleteComment(int id)
        {
            if (Viewer is not (int userId, bool isAdmin)) return Unauthorized();
            var comment = _repository.GetComment(id);
            var book = comment == null ? null : _repository.GetBook(comment.BookId);
            if (comment == null || book == null || !FicLibraryAccess.CanViewBook(book, userId, isAdmin))
                return NotFound(new { message = "Comment not found" });
            if (!FicLibraryAccess.CanDeleteComment(comment, userId, isAdmin)) return NotYours("delete this comment");

            _repository.DeleteComment(id);
            return Ok(new { bookId = comment.BookId });
        }

        // ================= Helpers =================

        /// <summary>The signed-in member's id and whether they're an Administrator, or null.</summary>
        private (int UserId, bool IsAdmin)? Viewer =>
            int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) && id > 0
                ? (id, User.IsInRole("Administrator"))
                : null;

        private string Filter(string text, int maxLength)
        {
            var filtered = WordFilterApplier.Apply(text.Trim(), _wordFilters.GetAll());
            return filtered.Length > maxLength ? filtered[..maxLength] : filtered;
        }

        private bool TryLoadChapter(int id, int userId, bool isAdmin, out Book book, out Chapter chapter)
        {
            book = null!;
            chapter = _repository.GetChapter(id)!;
            if (chapter == null) return false;
            var found = _repository.GetBook(chapter.BookId);
            if (found == null || !FicLibraryAccess.CanViewChapter(found, chapter, userId, isAdmin)) return false;
            book = found;
            return true;
        }

        private bool TryLoadPage(int id, int userId, bool isAdmin, out Book book, out Chapter chapter, out Page page)
        {
            book = null!;
            chapter = null!;
            page = _repository.GetPage(id)!;
            return page != null && TryLoadChapter(page.ChapterId, userId, isAdmin, out book, out chapter);
        }

        // Edits to something readers can see move the book up the library.
        private void TouchIfVisible(Book book, Chapter chapter)
        {
            if (book.IsPublished && chapter.IsPublished)
                _repository.TouchBook(book.Id);
        }

        private NotFoundObjectResult BookNotFound() => NotFound(new { message = "Book not found" });
        private NotFoundObjectResult ChapterNotFound() => NotFound(new { message = "Chapter not found" });
        private NotFoundObjectResult PageNotFound() => NotFound(new { message = "Page not found" });

        private ObjectResult NotYours(string action) =>
            StatusCode(StatusCodes.Status403Forbidden, new { message = $"You can't {action}." });
    }

    public class SetLikeRequest
    {
        public bool Liked { get; set; }
    }
}
