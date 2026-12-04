namespace MvcBB.FicLibrary.App
{
    /// <summary>
    /// Client for MvcBB.FicLibrary.Api. Every call carries the signed-in
    /// member's own token. Failures the member should see come back as
    /// <see cref="FicLibraryServiceException"/>; reads of something that doesn't
    /// exist (or is a draft the member can't see) return null.
    /// </summary>
    public interface IFicLibraryService
    {
        Task<PagedBooksDto> SearchAsync(string? query, BookSearchField by, int? authorId, int page, int pageSize);
        Task<IReadOnlyList<BookDto>> GetMyBooksAsync();

        /// <summary>Other authors' draft books, one page at a time. Administrators only.</summary>
        Task<PagedBooksDto> GetOthersDraftsAsync(int page, int pageSize);

        Task<BookDetailsDto?> GetBookAsync(int id);
        Task<BookDto> CreateBookAsync(string title, string description, string? imageFileName);

        /// <summary>Returns the image file the book no longer uses, if any, for removal from disk.</summary>
        Task<string?> UpdateBookAsync(int id, string title, string description, string? imageFileName);

        Task SetBookPublishedAsync(int id, bool isPublished, bool includeChapters);

        /// <summary>Returns the book's image file, if any, for removal from disk.</summary>
        Task<string?> DeleteBookAsync(int id);

        Task<ChapterDetailsDto?> GetChapterAsync(int id, int page);
        Task<ChapterDto> CreateChapterAsync(int bookId, string title, int? chapterNumber);
        Task UpdateChapterAsync(int id, string title, int? chapterNumber);

        /// <summary>Returns true if publishing the chapter also published its (draft) book.</summary>
        Task<bool> SetChapterPublishedAsync(int id, bool isPublished);

        Task MoveChapterAsync(int id, int direction);

        /// <summary>Returns the id of the book the chapter belonged to.</summary>
        Task<int> DeleteChapterAsync(int id);

        Task<PageDto?> GetPageAsync(int id);
        Task<PageDto> CreatePageAsync(int chapterId, string content);
        Task UpdatePageAsync(int id, string content);
        Task MovePageAsync(int id, int direction);

        /// <summary>Returns the id of the chapter the page belonged to.</summary>
        Task<int> DeletePageAsync(int id);

        Task SetLikeAsync(int bookId, bool liked);
        Task AddCommentAsync(int bookId, string content);

        /// <summary>Returns the id of the book the comment was on.</summary>
        Task<int> DeleteCommentAsync(int id);

        /// <summary>Core's active smilies (code to image markup), cached briefly. Empty if they can't be loaded.</summary>
        Task<Dictionary<string, string>> GetSmiliesAsync();
    }
}
