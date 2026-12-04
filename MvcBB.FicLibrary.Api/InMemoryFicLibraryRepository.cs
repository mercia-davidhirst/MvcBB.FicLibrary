using MvcBB.API.InMemory;

namespace MvcBB.FicLibrary.Api
{
    /// <summary>
    /// This mod's own in-process store for DataProvider=InMemory, mirroring
    /// core's InMemoryStore pattern but scoped to this mod's data. Registered
    /// as a singleton, so every access goes through <see cref="Lock"/>.
    /// </summary>
    public class FicLibraryInMemoryStore
    {
        public object Lock { get; } = new();
        public List<Book> Books { get; } = new();
        public List<Chapter> Chapters { get; } = new();
        public List<Page> Pages { get; } = new();
        public List<(int BookId, int UserId, DateTime CreatedAt)> Likes { get; } = new();
        public List<BookComment> Comments { get; } = new();
        public int NextId;
    }

    public class InMemoryFicLibraryRepository : IFicLibraryRepository
    {
        private readonly FicLibraryInMemoryStore _store;
        private readonly InMemoryStore _coreStore;

        public InMemoryFicLibraryRepository(FicLibraryInMemoryStore store, InMemoryStore coreStore)
        {
            _store = store;
            _coreStore = coreStore;
        }

        private string UsernameOf(int userId) =>
            _coreStore.Users.FirstOrDefault(u => u.Id == userId)?.Username ?? string.Empty;

        private int NewId() => ++_store.NextId;

        // ---- Books ----

        public PagedBooks SearchPublished(string? query, BookSearchField field, int? authorUserId, int page, int pageSize)
        {
            lock (_store.Lock)
            {
                var text = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
                var matches = _store.Books
                    .Where(b => b.IsPublished)
                    .Where(b => authorUserId == null || b.AuthorUserId == authorUserId)
                    .Select(CopyBook)
                    .Where(b => text == null
                        || (field != BookSearchField.Author && b.Title.Contains(text, StringComparison.OrdinalIgnoreCase))
                        || (field != BookSearchField.Title && b.AuthorUsername.Contains(text, StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(b => b.UpdatedAt).ThenByDescending(b => b.Id)
                    .ToList();

                return new PagedBooks
                {
                    Items = matches.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
                    Page = page,
                    PageSize = pageSize,
                    TotalCount = matches.Count
                };
            }
        }

        public IReadOnlyList<Book> GetByAuthor(int authorUserId)
        {
            lock (_store.Lock)
            {
                return _store.Books.Where(b => b.AuthorUserId == authorUserId)
                    .OrderByDescending(b => b.UpdatedAt).ThenByDescending(b => b.Id)
                    .Select(CopyBook).ToList();
            }
        }

        public PagedBooks GetOthersDrafts(int exceptUserId, int page, int pageSize)
        {
            lock (_store.Lock)
            {
                var matches = _store.Books
                    .Where(b => !b.IsPublished && b.AuthorUserId != exceptUserId)
                    .Select(CopyBook)
                    .OrderByDescending(b => b.UpdatedAt).ThenByDescending(b => b.Id)
                    .ToList();

                return new PagedBooks
                {
                    Items = matches.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
                    Page = page,
                    PageSize = pageSize,
                    TotalCount = matches.Count
                };
            }
        }

        public Book? GetBook(int id)
        {
            lock (_store.Lock)
            {
                var book = _store.Books.FirstOrDefault(b => b.Id == id);
                return book == null ? null : CopyBook(book);
            }
        }

        public bool ImageInUse(string imageFileName, int? exceptBookId)
        {
            lock (_store.Lock)
            {
                return _store.Books.Any(b => b.Id != exceptBookId && string.Equals(b.ImageFileName, imageFileName, StringComparison.OrdinalIgnoreCase));
            }
        }

        public Book AddBook(Book book)
        {
            lock (_store.Lock)
            {
                var now = DateTime.UtcNow;
                var stored = new Book
                {
                    Id = NewId(),
                    AuthorUserId = book.AuthorUserId,
                    Title = book.Title,
                    Description = book.Description,
                    ImageFileName = book.ImageFileName,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _store.Books.Add(stored);
                return CopyBook(stored);
            }
        }

        public void UpdateBook(Book book)
        {
            lock (_store.Lock)
            {
                var existing = _store.Books.FirstOrDefault(b => b.Id == book.Id);
                if (existing == null) return;
                existing.Title = book.Title;
                existing.Description = book.Description;
                existing.ImageFileName = book.ImageFileName;
                if (existing.IsPublished) existing.UpdatedAt = DateTime.UtcNow;
            }
        }

        public void SetBookPublished(int id, bool isPublished, bool includeChapters)
        {
            lock (_store.Lock)
            {
                var book = _store.Books.FirstOrDefault(b => b.Id == id);
                if (book == null) return;
                var now = DateTime.UtcNow;
                book.IsPublished = isPublished;
                if (isPublished)
                {
                    book.PublishedAt ??= now;
                    book.UpdatedAt = now;
                    if (includeChapters)
                    {
                        foreach (var chapter in _store.Chapters.Where(c => c.BookId == id && !c.IsPublished))
                        {
                            chapter.IsPublished = true;
                            chapter.PublishedAt ??= now;
                        }
                    }
                }
            }
        }

        public void TouchBook(int id)
        {
            lock (_store.Lock)
            {
                var book = _store.Books.FirstOrDefault(b => b.Id == id);
                if (book != null) book.UpdatedAt = DateTime.UtcNow;
            }
        }

        public void DeleteBook(int id)
        {
            lock (_store.Lock)
            {
                var chapterIds = _store.Chapters.Where(c => c.BookId == id).Select(c => c.Id).ToHashSet();
                _store.Pages.RemoveAll(p => chapterIds.Contains(p.ChapterId));
                _store.Chapters.RemoveAll(c => c.BookId == id);
                _store.Likes.RemoveAll(l => l.BookId == id);
                _store.Comments.RemoveAll(c => c.BookId == id);
                _store.Books.RemoveAll(b => b.Id == id);
            }
        }

        // ---- Chapters ----

        public IReadOnlyList<Chapter> GetChapters(int bookId)
        {
            lock (_store.Lock)
            {
                return _store.Chapters.Where(c => c.BookId == bookId)
                    .OrderBy(c => c.Position).ThenBy(c => c.Id)
                    .Select(CopyChapter).ToList();
            }
        }

        public Chapter? GetChapter(int id)
        {
            lock (_store.Lock)
            {
                var chapter = _store.Chapters.FirstOrDefault(c => c.Id == id);
                return chapter == null ? null : CopyChapter(chapter);
            }
        }

        public Chapter AddChapter(Chapter chapter)
        {
            lock (_store.Lock)
            {
                var now = DateTime.UtcNow;
                var siblings = _store.Chapters.Where(c => c.BookId == chapter.BookId).ToList();
                var stored = new Chapter
                {
                    Id = NewId(),
                    BookId = chapter.BookId,
                    Title = chapter.Title,
                    ChapterNumber = chapter.ChapterNumber,
                    Position = siblings.Count == 0 ? 1 : siblings.Max(c => c.Position) + 1,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _store.Chapters.Add(stored);
                return CopyChapter(stored);
            }
        }

        public void UpdateChapter(Chapter chapter)
        {
            lock (_store.Lock)
            {
                var existing = _store.Chapters.FirstOrDefault(c => c.Id == chapter.Id);
                if (existing == null) return;
                existing.Title = chapter.Title;
                existing.ChapterNumber = chapter.ChapterNumber;
                existing.UpdatedAt = DateTime.UtcNow;
            }
        }

        public void SetChapterPublished(int id, bool isPublished)
        {
            lock (_store.Lock)
            {
                var chapter = _store.Chapters.FirstOrDefault(c => c.Id == id);
                if (chapter == null) return;
                var now = DateTime.UtcNow;
                chapter.IsPublished = isPublished;
                if (isPublished) chapter.PublishedAt ??= now;
                chapter.UpdatedAt = now;
            }
        }

        public bool MoveChapter(int id, int direction)
        {
            lock (_store.Lock)
            {
                var chapter = _store.Chapters.FirstOrDefault(c => c.Id == id);
                if (chapter == null) return false;
                var ordered = _store.Chapters.Where(c => c.BookId == chapter.BookId).OrderBy(c => c.Position).ThenBy(c => c.Id).ToList();
                return SwapInList(ordered, ordered.IndexOf(chapter), direction, c => c.Position, (c, p) => c.Position = p);
            }
        }

        public void DeleteChapter(int id)
        {
            lock (_store.Lock)
            {
                _store.Pages.RemoveAll(p => p.ChapterId == id);
                _store.Chapters.RemoveAll(c => c.Id == id);
            }
        }

        // ---- Pages ----

        public IReadOnlyList<Page> GetPages(int chapterId)
        {
            lock (_store.Lock)
            {
                return _store.Pages.Where(p => p.ChapterId == chapterId)
                    .OrderBy(p => p.Position).ThenBy(p => p.Id)
                    .Select(p => CopyPage(p, includeContent: false)).ToList();
            }
        }

        public Page? GetPage(int id)
        {
            lock (_store.Lock)
            {
                var page = _store.Pages.FirstOrDefault(p => p.Id == id);
                return page == null ? null : CopyPage(page, includeContent: true);
            }
        }

        public Page AddPage(Page page)
        {
            lock (_store.Lock)
            {
                var now = DateTime.UtcNow;
                var siblings = _store.Pages.Where(p => p.ChapterId == page.ChapterId).ToList();
                var stored = new Page
                {
                    Id = NewId(),
                    ChapterId = page.ChapterId,
                    Position = siblings.Count == 0 ? 1 : siblings.Max(p => p.Position) + 1,
                    Content = page.Content,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _store.Pages.Add(stored);
                return CopyPage(stored, includeContent: true);
            }
        }

        public void UpdatePage(Page page)
        {
            lock (_store.Lock)
            {
                var existing = _store.Pages.FirstOrDefault(p => p.Id == page.Id);
                if (existing == null) return;
                existing.Content = page.Content;
                existing.UpdatedAt = DateTime.UtcNow;
            }
        }

        public bool MovePage(int id, int direction)
        {
            lock (_store.Lock)
            {
                var page = _store.Pages.FirstOrDefault(p => p.Id == id);
                if (page == null) return false;
                var ordered = _store.Pages.Where(p => p.ChapterId == page.ChapterId).OrderBy(p => p.Position).ThenBy(p => p.Id).ToList();
                return SwapInList(ordered, ordered.IndexOf(page), direction, p => p.Position, (p, pos) => p.Position = pos);
            }
        }

        public void DeletePage(int id)
        {
            lock (_store.Lock)
            {
                _store.Pages.RemoveAll(p => p.Id == id);
            }
        }

        // ---- Likes ----

        public bool HasLiked(int bookId, int userId)
        {
            lock (_store.Lock)
            {
                return _store.Likes.Any(l => l.BookId == bookId && l.UserId == userId);
            }
        }

        public void SetLike(int bookId, int userId, bool liked)
        {
            lock (_store.Lock)
            {
                var exists = _store.Likes.Any(l => l.BookId == bookId && l.UserId == userId);
                if (liked && !exists)
                    _store.Likes.Add((bookId, userId, DateTime.UtcNow));
                else if (!liked)
                    _store.Likes.RemoveAll(l => l.BookId == bookId && l.UserId == userId);
            }
        }

        // ---- Comments ----

        public IReadOnlyList<BookComment> GetComments(int bookId)
        {
            lock (_store.Lock)
            {
                return _store.Comments.Where(c => c.BookId == bookId)
                    .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
                    .Select(CopyComment).ToList();
            }
        }

        public BookComment? GetComment(int id)
        {
            lock (_store.Lock)
            {
                var comment = _store.Comments.FirstOrDefault(c => c.Id == id);
                return comment == null ? null : CopyComment(comment);
            }
        }

        public BookComment AddComment(BookComment comment)
        {
            lock (_store.Lock)
            {
                var stored = new BookComment
                {
                    Id = NewId(),
                    BookId = comment.BookId,
                    UserId = comment.UserId,
                    Content = comment.Content,
                    CreatedAt = DateTime.UtcNow
                };
                _store.Comments.Add(stored);
                return CopyComment(stored);
            }
        }

        public void DeleteComment(int id)
        {
            lock (_store.Lock)
            {
                _store.Comments.RemoveAll(c => c.Id == id);
            }
        }

        private static bool SwapInList<T>(List<T> ordered, int index, int direction, Func<T, int> getPosition, Action<T, int> setPosition)
        {
            var target = index + direction;
            if (index < 0 || direction is not (-1 or 1) || target < 0 || target >= ordered.Count)
                return false;

            var row = new PositionRow { Position = getPosition(ordered[index]) };
            var neighbour = new PositionRow { Position = getPosition(ordered[target]) };
            var (newRow, newNeighbour) = PositionRow.Swapped(row, neighbour, direction);
            setPosition(ordered[index], newRow);
            setPosition(ordered[target], newNeighbour);
            return true;
        }

        // Copies, so callers can't change the shared store by accident.
        private Book CopyBook(Book b) => new()
        {
            Id = b.Id,
            AuthorUserId = b.AuthorUserId,
            AuthorUsername = UsernameOf(b.AuthorUserId),
            Title = b.Title,
            Description = b.Description,
            ImageFileName = b.ImageFileName,
            IsPublished = b.IsPublished,
            PublishedAt = b.PublishedAt,
            CreatedAt = b.CreatedAt,
            UpdatedAt = b.UpdatedAt,
            ChapterCount = _store.Chapters.Count(c => c.BookId == b.Id),
            PublishedChapterCount = _store.Chapters.Count(c => c.BookId == b.Id && c.IsPublished),
            LikeCount = _store.Likes.Count(l => l.BookId == b.Id),
            CommentCount = _store.Comments.Count(c => c.BookId == b.Id)
        };

        private Chapter CopyChapter(Chapter c) => new()
        {
            Id = c.Id,
            BookId = c.BookId,
            Title = c.Title,
            ChapterNumber = c.ChapterNumber,
            Position = c.Position,
            IsPublished = c.IsPublished,
            PublishedAt = c.PublishedAt,
            CreatedAt = c.CreatedAt,
            UpdatedAt = c.UpdatedAt,
            PageCount = _store.Pages.Count(p => p.ChapterId == c.Id)
        };

        private static Page CopyPage(Page p, bool includeContent) => new()
        {
            Id = p.Id,
            ChapterId = p.ChapterId,
            Position = p.Position,
            Content = includeContent ? p.Content : string.Empty,
            Length = p.Content.Length,
            CreatedAt = p.CreatedAt,
            UpdatedAt = p.UpdatedAt
        };

        private BookComment CopyComment(BookComment c) => new()
        {
            Id = c.Id,
            BookId = c.BookId,
            UserId = c.UserId,
            Username = UsernameOf(c.UserId),
            Content = c.Content,
            CreatedAt = c.CreatedAt
        };
    }
}
