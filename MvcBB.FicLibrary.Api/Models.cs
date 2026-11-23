namespace MvcBB.FicLibrary.Api
{
    /// <summary>A book: the top level of the library. Starts as a draft.</summary>
    public class Book
    {
        public int Id { get; set; }
        public int AuthorUserId { get; set; }

        /// <summary>Joined from core's Users table on read.</summary>
        public string AuthorUsername { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        /// <summary>BBCode, rendered by core's encoding renderer.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Stored cover image file name (see <see cref="BookImageFile"/>), or null for none.</summary>
        public string? ImageFileName { get; set; }

        public bool IsPublished { get; set; }

        /// <summary>When the book was first published. Kept when it goes back to draft.</summary>
        public DateTime? PublishedAt { get; set; }

        public DateTime CreatedAt { get; set; }

        /// <summary>Last visible change (publishing, or editing published content). The library sorts by this.</summary>
        public DateTime UpdatedAt { get; set; }

        // Computed on read.
        public int ChapterCount { get; set; }
        public int PublishedChapterCount { get; set; }
        public int LikeCount { get; set; }
        public int CommentCount { get; set; }
    }

    /// <summary>A section of a book: a chapter, prologue, appendix and so on.</summary>
    public class Chapter
    {
        public int Id { get; set; }
        public int BookId { get; set; }
        public string Title { get; set; } = string.Empty;

        /// <summary>Optional: a prologue or appendix has none.</summary>
        public int? ChapterNumber { get; set; }

        /// <summary>Reading order within the book. Only the relative order matters.</summary>
        public int Position { get; set; }

        public bool IsPublished { get; set; }
        public DateTime? PublishedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        /// <summary>Computed on read.</summary>
        public int PageCount { get; set; }
    }

    /// <summary>One page of a chapter: a block of BBCode, like a forum post.</summary>
    public class Page
    {
        public int Id { get; set; }
        public int ChapterId { get; set; }

        /// <summary>Reading order within the chapter. Only the relative order matters.</summary>
        public int Position { get; set; }

        /// <summary>Empty in page lists, filled when a single page is read.</summary>
        public string Content { get; set; } = string.Empty;

        /// <summary>Length of the content in characters (filled in page lists too).</summary>
        public int Length { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class BookComment
    {
        public int Id { get; set; }
        public int BookId { get; set; }
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }

        /// <summary>Set by the API for the viewer: their own comment, or they're an Administrator.</summary>
        public bool CanDelete { get; set; }
    }

    public class PagedBooks
    {
        public IReadOnlyList<Book> Items { get; set; } = Array.Empty<Book>();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
    }

    /// <summary>Which fields the library search matches.</summary>
    public enum BookSearchField
    {
        TitleOrAuthor = 0,
        Title = 1,
        Author = 2
    }

    /// <summary>What the viewer may do with a book (worked out by <see cref="FicLibraryAccess"/>).</summary>
    public class BookPermissions
    {
        public bool IsAuthor { get; set; }
        public bool CanEdit { get; set; }
        public bool CanDelete { get; set; }
        public bool CanPublish { get; set; }
        public bool CanUnpublish { get; set; }
        public bool CanLike { get; set; }
        public bool CanComment { get; set; }
    }

    public class BookDetails
    {
        public Book Book { get; set; } = new();

        /// <summary>The chapters this viewer can see, in reading order.</summary>
        public IReadOnlyList<Chapter> Chapters { get; set; } = Array.Empty<Chapter>();

        public IReadOnlyList<BookComment> Comments { get; set; } = Array.Empty<BookComment>();
        public bool LikedByCurrentUser { get; set; }
        public BookPermissions Permissions { get; set; } = new();
    }

    public class ChapterDetails
    {
        public Book Book { get; set; } = new();
        public Chapter Chapter { get; set; } = new();

        /// <summary>Every page of the chapter, in order, without content.</summary>
        public IReadOnlyList<Page> Pages { get; set; } = Array.Empty<Page>();

        /// <summary>The requested page with its content, or null if the chapter has no pages.</summary>
        public Page? CurrentPage { get; set; }

        /// <summary>1-based number of <see cref="CurrentPage"/>, or 0.</summary>
        public int CurrentPageNumber { get; set; }

        public int? PreviousChapterId { get; set; }
        public int? NextChapterId { get; set; }
        public BookPermissions Permissions { get; set; } = new();
    }
}
