using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MvcBB.ModKit;

namespace MvcBB.FicLibrary.App
{
    /// <summary>
    /// The library's pages. Signed-in members only, everywhere. The API makes
    /// every permission decision; the flags it returns (BookPermissionsDto)
    /// only decide which buttons to show.
    /// </summary>
    [Mod(FicLibraryAppMod.ModId)]
    [Authorize]
    public class FicLibraryController : Controller
    {
        public const int LibraryPageSize = 20;
        public const int DraftsPageSize = 10;

        private readonly IFicLibraryService _service;
        private readonly IBookImageStorage _imageStorage;
        private readonly FicLibraryRateLimiter _rateLimiter;

        public FicLibraryController(IFicLibraryService service, IBookImageStorage imageStorage, FicLibraryRateLimiter rateLimiter)
        {
            _service = service;
            _imageStorage = imageStorage;
            _rateLimiter = rateLimiter;
        }

        // ================= Library =================

        /// <summary>Latest published books, a title/author search, and the member's own books.</summary>
        public async Task<IActionResult> Index(string? q, BookSearchField by = BookSearchField.TitleOrAuthor, int? authorId = null, int page = 1, int draftPage = 1)
        {
            if (!Enum.IsDefined(by)) by = BookSearchField.TitleOrAuthor;
            var model = new LibraryIndexModel { Query = q?.Trim(), By = by, AuthorId = authorId is > 0 ? authorId : null };
            try
            {
                model.Results = await _service.SearchAsync(model.Query, by, model.AuthorId, Math.Max(page, 1), LibraryPageSize);
                model.MyBooks = await _service.GetMyBooksAsync();
                if (User.IsInRole("Administrator"))
                    model.OthersDrafts = await _service.GetOthersDraftsAsync(Math.Max(draftPage, 1), DraftsPageSize);
                if (model.AuthorId != null)
                    model.AuthorName = model.Results.Items.FirstOrDefault()?.AuthorUsername;
            }
            catch (FicLibraryServiceException ex)
            {
                TempData["Error"] = ex.Message;
            }
            return View(model);
        }

        /// <summary>A book's cover page: description, chapters, likes and comments.</summary>
        public async Task<IActionResult> Book(int id)
        {
            try
            {
                var details = await _service.GetBookAsync(id);
                if (details == null) return NotFound();
                ViewBag.Smilies = await _service.GetSmiliesAsync();
                return View(details);
            }
            catch (FicLibraryServiceException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        /// <summary>
        /// Serves a stored cover image. Images live outside wwwroot, so this is
        /// the only way to open one, and only for signed-in members.
        /// </summary>
        [HttpGet("/images/ficlibrary/{fileName}")]
        public IActionResult CoverImage(string fileName)
        {
            var filePath = _imageStorage.GetImageFilePath(fileName);
            if (filePath == null) return NotFound();

            Response.Headers["X-Content-Type-Options"] = "nosniff";
            // Stored names are random and never reused, so a day's browser
            // caching is safe. "private": shared caches must not keep
            // members-only files.
            Response.Headers["Cache-Control"] = "private, max-age=86400";
            return PhysicalFile(filePath, BookImageStorageService.ContentTypeFor(filePath), enableRangeProcessing: false);
        }

        // ================= Books =================

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            await LoadSmiliesAsync();
            return View("BookForm", new BookFormModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(BookImageStorageService.MaxFileSizeBytes + 256 * 1024)]
        public async Task<IActionResult> Create(BookFormModel form)
        {
            form.Id = 0;
            if (!ModelState.IsValid) return await BookFormAsync(form);

            string? savedImage = null;
            try
            {
                if (form.Image != null)
                    savedImage = await SaveImageAsync(form.Image);

                var created = await _service.CreateBookAsync(form.Title, form.Description, savedImage);
                TempData["Success"] = "Your book has been created as a draft. Add chapters and pages, then publish it when you're ready.";
                return RedirectToAction(nameof(Book), new { id = created.Id });
            }
            catch (FicLibraryServiceException ex)
            {
                // The API didn't record it, so nothing points at this file.
                _imageStorage.DeleteImage(savedImage);
                ModelState.AddModelError(string.Empty, ex.Message);
                return await BookFormAsync(form);
            }
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var details = await _service.GetBookAsync(id);
            if (details == null) return NotFound();
            if (!details.Permissions.CanEdit) return Forbid();

            return await BookFormAsync(new BookFormModel
            {
                Id = id,
                Title = details.Book.Title,
                Description = details.Book.Description,
                CurrentImageUrl = details.Book.ImageUrl
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(BookImageStorageService.MaxFileSizeBytes + 256 * 1024)]
        public async Task<IActionResult> Edit(int id, BookFormModel form)
        {
            var details = await _service.GetBookAsync(id);
            if (details == null) return NotFound();
            if (!details.Permissions.CanEdit) return Forbid();

            form.Id = id;
            form.CurrentImageUrl = details.Book.ImageUrl;
            if (!ModelState.IsValid) return await BookFormAsync(form);

            string? savedImage = null;
            try
            {
                if (form.Image != null)
                    savedImage = await SaveImageAsync(form.Image);

                var imageFileName = savedImage ?? (form.RemoveImage ? null : details.Book.ImageFileName);
                var removedImage = await _service.UpdateBookAsync(id, form.Title, form.Description, imageFileName);
                _imageStorage.DeleteImage(removedImage);

                TempData["Success"] = "Book saved.";
                return RedirectToAction(nameof(Book), new { id });
            }
            catch (FicLibraryServiceException ex)
            {
                _imageStorage.DeleteImage(savedImage);
                ModelState.AddModelError(string.Empty, ex.Message);
                return await BookFormAsync(form);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> Publish(int id, bool includeChapters) => RunAsync(
            async () =>
            {
                await _service.SetBookPublishedAsync(id, true, includeChapters);
                TempData["Success"] = includeChapters
                    ? "The book and all its chapters are published."
                    : "The book is published. Only its published chapters can be read.";
            },
            () => RedirectToAction(nameof(Book), new { id }));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> Unpublish(int id) => RunAsync(
            async () =>
            {
                await _service.SetBookPublishedAsync(id, false, false);
                TempData["Success"] = "The book is back to draft. Only its author and administrators can see it.";
            },
            () => RedirectToAction(nameof(Book), new { id }));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                var removedImage = await _service.DeleteBookAsync(id);
                _imageStorage.DeleteImage(removedImage);
                TempData["Success"] = "Book deleted.";
                return RedirectToAction(nameof(Index));
            }
            catch (FicLibraryServiceException ex)
            {
                TempData["Error"] = ex.Message;
                return ex.NotFound ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Book), new { id });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> Like(int id, bool liked) => RunAsync(
            () => _service.SetLikeAsync(id, liked),
            () => RedirectToAction(nameof(Book), new { id }));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> AddComment(int id, string? content) => RunAsync(
            async () =>
            {
                content = content?.Trim();
                if (string.IsNullOrEmpty(content))
                    throw new FicLibraryServiceException("The comment is empty.");
                if (content.Length > FicLibraryLimits.CommentLength)
                    throw new FicLibraryServiceException("Comments can be up to 2000 characters.");
                if (CurrentUserId is not int userId || !_rateLimiter.TryAcquire(FicLibraryRateLimiter.LimitedAction.Comment, userId))
                    throw new FicLibraryServiceException("You've posted a lot of comments in a short time. Please wait a few minutes and try again.");

                await _service.AddCommentAsync(id, content);
            },
            () => Redirect(Url.Action(nameof(Book), new { id }) + "#comments"));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteComment(int id, int bookId)
        {
            try
            {
                await _service.DeleteCommentAsync(id);
                TempData["Success"] = "Comment deleted.";
            }
            catch (FicLibraryServiceException ex)
            {
                TempData["Error"] = ex.Message;
            }
            return Redirect(Url.Action(nameof(Book), new { id = bookId }) + "#comments");
        }

        // ================= Chapters =================

        /// <summary>Reads a chapter, one page at a time.</summary>
        public async Task<IActionResult> Chapter(int id, int page = 1)
        {
            try
            {
                var details = await _service.GetChapterAsync(id, Math.Max(page, 1));
                if (details == null) return NotFound();
                ViewBag.Smilies = await _service.GetSmiliesAsync();
                return View(details);
            }
            catch (FicLibraryServiceException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpGet]
        public async Task<IActionResult> AddChapter(int bookId)
        {
            var details = await _service.GetBookAsync(bookId);
            if (details == null) return NotFound();
            if (!details.Permissions.CanEdit) return Forbid();
            return View("ChapterForm", new ChapterFormModel { BookId = bookId, BookTitle = details.Book.Title });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddChapter(ChapterFormModel form)
        {
            form.Id = 0;
            if (!ModelState.IsValid) return await ChapterFormAsync(form);
            try
            {
                var created = await _service.CreateChapterAsync(form.BookId, form.Title, form.ChapterNumber);
                TempData["Success"] = "Chapter added as a draft. Now add its first page.";
                return RedirectToAction(nameof(AddPage), new { chapterId = created.Id });
            }
            catch (FicLibraryServiceException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return await ChapterFormAsync(form);
            }
        }

        [HttpGet]
        public async Task<IActionResult> EditChapter(int id)
        {
            var details = await _service.GetChapterAsync(id, 1);
            if (details == null) return NotFound();
            if (!details.Permissions.CanEdit) return Forbid();
            return View("ChapterForm", new ChapterFormModel
            {
                Id = id,
                BookId = details.Book.Id,
                BookTitle = details.Book.Title,
                Title = details.Chapter.Title,
                ChapterNumber = details.Chapter.ChapterNumber
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditChapter(int id, ChapterFormModel form)
        {
            form.Id = id;
            if (!ModelState.IsValid) return await ChapterFormAsync(form);
            try
            {
                await _service.UpdateChapterAsync(id, form.Title, form.ChapterNumber);
                TempData["Success"] = "Chapter saved.";
                return RedirectToAction(nameof(Chapter), new { id });
            }
            catch (FicLibraryServiceException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return await ChapterFormAsync(form);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> PublishChapter(int id) => RunAsync(
            async () =>
            {
                var bookPublished = await _service.SetChapterPublishedAsync(id, true);
                TempData["Success"] = bookPublished
                    ? "Chapter published. The book was a draft, so it's now published too (its other chapters stay as they were)."
                    : "Chapter published.";
            },
            () => RedirectToAction(nameof(Chapter), new { id }));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> UnpublishChapter(int id) => RunAsync(
            async () =>
            {
                await _service.SetChapterPublishedAsync(id, false);
                TempData["Success"] = "The chapter is back to draft.";
            },
            () => RedirectToAction(nameof(Chapter), new { id }));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> MoveChapter(int id, int bookId, int direction) => RunAsync(
            () => _service.MoveChapterAsync(id, Math.Sign(direction)),
            () => Redirect(Url.Action(nameof(Book), new { id = bookId }) + "#chapters"));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteChapter(int id, int bookId)
        {
            try
            {
                bookId = await _service.DeleteChapterAsync(id);
                TempData["Success"] = "Chapter deleted.";
            }
            catch (FicLibraryServiceException ex)
            {
                TempData["Error"] = ex.Message;
            }
            return bookId > 0 ? RedirectToAction(nameof(Book), new { id = bookId }) : RedirectToAction(nameof(Index));
        }

        // ================= Pages =================

        [HttpGet]
        public async Task<IActionResult> AddPage(int chapterId)
        {
            var details = await _service.GetChapterAsync(chapterId, 1);
            if (details == null) return NotFound();
            if (!details.Permissions.CanEdit) return Forbid();
            return await PageFormAsync(new PageFormModel { ChapterId = chapterId }, details);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddPage(PageFormModel form)
        {
            form.Id = 0;
            if (!ModelState.IsValid) return await PageFormAsync(form);
            try
            {
                await _service.CreatePageAsync(form.ChapterId, form.Content);
                var chapter = await _service.GetChapterAsync(form.ChapterId, int.MaxValue);
                TempData["Success"] = "Page added.";
                return RedirectToAction(nameof(Chapter), new { id = form.ChapterId, page = chapter?.CurrentPageNumber ?? 1 });
            }
            catch (FicLibraryServiceException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return await PageFormAsync(form);
            }
        }

        [HttpGet]
        public async Task<IActionResult> EditPage(int id)
        {
            var page = await _service.GetPageAsync(id);
            if (page == null) return NotFound();
            var details = await _service.GetChapterAsync(page.ChapterId, 1);
            if (details == null) return NotFound();
            if (!details.Permissions.CanEdit) return Forbid();
            return await PageFormAsync(new PageFormModel { Id = id, ChapterId = page.ChapterId, Content = page.Content }, details);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditPage(int id, PageFormModel form)
        {
            var page = await _service.GetPageAsync(id);
            if (page == null) return NotFound();
            form.Id = id;
            form.ChapterId = page.ChapterId;
            if (!ModelState.IsValid) return await PageFormAsync(form);
            try
            {
                await _service.UpdatePageAsync(id, form.Content);
                var chapter = await _service.GetChapterAsync(page.ChapterId, 1);
                var number = chapter?.Pages.FindIndex(p => p.Id == id) + 1 ?? 1;
                TempData["Success"] = "Page saved.";
                return RedirectToAction(nameof(Chapter), new { id = page.ChapterId, page = Math.Max(number, 1) });
            }
            catch (FicLibraryServiceException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return await PageFormAsync(form);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> MovePage(int id, int chapterId, int direction, int currentPage) => RunAsync(
            () => _service.MovePageAsync(id, Math.Sign(direction)),
            () => RedirectToAction(nameof(Chapter), new { id = chapterId, page = Math.Max(currentPage + Math.Sign(direction), 1) }));

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeletePage(int id, int chapterId, int currentPage)
        {
            try
            {
                chapterId = await _service.DeletePageAsync(id);
                TempData["Success"] = "Page deleted.";
            }
            catch (FicLibraryServiceException ex)
            {
                TempData["Error"] = ex.Message;
            }
            return chapterId > 0
                ? RedirectToAction(nameof(Chapter), new { id = chapterId, page = Math.Max(currentPage - 1, 1) })
                : RedirectToAction(nameof(Index));
        }

        // ================= Helpers =================

        /// <summary>
        /// Any API failure an action didn't handle itself (an expired session
        /// while opening an edit form, say) becomes a message on the library
        /// page rather than an error page.
        /// </summary>
        public override void OnActionExecuted(Microsoft.AspNetCore.Mvc.Filters.ActionExecutedContext context)
        {
            if (context.Exception is FicLibraryServiceException ex && !context.ExceptionHandled)
            {
                TempData["Error"] = ex.Message;
                context.Result = RedirectToAction(nameof(Index));
                context.ExceptionHandled = true;
            }
            base.OnActionExecuted(context);
        }

        /// <summary>Runs an action that ends in a redirect, showing any API message on the next page.</summary>
        private async Task<IActionResult> RunAsync(Func<Task> action, Func<IActionResult> redirect)
        {
            try
            {
                await action();
            }
            catch (FicLibraryServiceException ex)
            {
                TempData["Error"] = ex.Message;
                if (ex.NotFound) return RedirectToAction(nameof(Index));
            }
            return redirect();
        }

        private async Task<string> SaveImageAsync(IFormFile image)
        {
            if (CurrentUserId is not int userId || !_rateLimiter.TryAcquire(FicLibraryRateLimiter.LimitedAction.ImageUpload, userId))
                throw new FicLibraryServiceException("You've uploaded a lot of images in a short time. Please wait a few minutes and try again.");

            return await _imageStorage.SaveImageAsync(image);
        }

        private async Task LoadSmiliesAsync() => ViewBag.Smilies = await _service.GetSmiliesAsync();

        private async Task<IActionResult> BookFormAsync(BookFormModel form)
        {
            await LoadSmiliesAsync();
            return View("BookForm", form);
        }

        private async Task<IActionResult> ChapterFormAsync(ChapterFormModel form)
        {
            // Headings come from the API, never from the posted form.
            try
            {
                form.BookTitle = (await _service.GetBookAsync(form.BookId))?.Book.Title;
            }
            catch (FicLibraryServiceException)
            {
                form.BookTitle = null;
            }
            return View("ChapterForm", form);
        }

        private async Task<IActionResult> PageFormAsync(PageFormModel form, ChapterDetailsDto? details = null)
        {
            try
            {
                details ??= await _service.GetChapterAsync(form.ChapterId, 1);
            }
            catch (FicLibraryServiceException)
            {
                details = null;
            }
            form.BookTitle = details?.Book.Title;
            form.ChapterTitle = details?.Chapter.DisplayTitle;
            ViewBag.BookId = details?.Book.Id;
            await LoadSmiliesAsync();
            return View("PageForm", form);
        }

        private int? CurrentUserId =>
            int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
    }
}
