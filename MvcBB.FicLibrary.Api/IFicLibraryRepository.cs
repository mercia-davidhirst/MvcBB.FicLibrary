namespace MvcBB.FicLibrary.Api
{
    public interface IFicLibraryRepository
    {
        // ---- Books ----

        /// <summary>
        /// Published books, most recently updated first. <paramref name="query"/>
        /// matches anywhere in the title and/or the author's username (ignoring
        /// case), as <paramref name="field"/> says. <paramref name="authorUserId"/>
        /// limits the list to one author.
        /// </summary>
        PagedBooks SearchPublished(string? query, BookSearchField field, int? authorUserId, int page, int pageSize);

        /// <summary>Every book by this author, drafts included, most recently updated first.</summary>
        IReadOnlyList<Book> GetByAuthor(int authorUserId);

        /// <summary>
        /// Draft books written by anyone except <paramref name="exceptUserId"/>, most
        /// recently updated first. For the Administrator's review list only.
        /// </summary>
        PagedBooks GetOthersDrafts(int exceptUserId, int page, int pageSize);

        Book? GetBook(int id);

        /// <summary>Whether another book (not <paramref name="exceptBookId"/>) already uses this image file.</summary>
        bool ImageInUse(string imageFileName, int? exceptBookId);

        /// <summary>Adds a draft book.</summary>
        Book AddBook(Book book);

        /// <summary>Saves the title, description and image.</summary>
        void UpdateBook(Book book);

        /// <summary>
        /// Publishes the book (and, with <paramref name="includeChapters"/>, every
        /// draft chapter), or returns it to draft. Chapters keep their own state
        /// when a book goes back to draft.
        /// </summary>
        void SetBookPublished(int id, bool isPublished, bool includeChapters);

        /// <summary>Marks the book as changed now, so it moves to the top of the library.</summary>
        void TouchBook(int id);

        /// <summary>Deletes the book with its chapters, pages, likes and comments.</summary>
        void DeleteBook(int id);

        // ---- Chapters ----

        /// <summary>Every chapter of the book in reading order, with page counts.</summary>
        IReadOnlyList<Chapter> GetChapters(int bookId);

        Chapter? GetChapter(int id);

        /// <summary>Adds a draft chapter at the end of the book.</summary>
        Chapter AddChapter(Chapter chapter);

        /// <summary>Saves the title and chapter number.</summary>
        void UpdateChapter(Chapter chapter);

        void SetChapterPublished(int id, bool isPublished);

        /// <summary>Swaps the chapter with its neighbour (-1 earlier, +1 later). False if it's already at that end.</summary>
        bool MoveChapter(int id, int direction);

        /// <summary>Deletes the chapter with its pages.</summary>
        void DeleteChapter(int id);

        // ---- Pages ----

        /// <summary>The chapter's pages in order, without their content (but with its length).</summary>
        IReadOnlyList<Page> GetPages(int chapterId);

        /// <summary>One page with its content.</summary>
        Page? GetPage(int id);

        /// <summary>Adds a page at the end of the chapter.</summary>
        Page AddPage(Page page);

        void UpdatePage(Page page);

        /// <summary>Swaps the page with its neighbour (-1 earlier, +1 later). False if it's already at that end.</summary>
        bool MovePage(int id, int direction);

        void DeletePage(int id);

        // ---- Likes ----

        bool HasLiked(int bookId, int userId);

        /// <summary>Adds or removes the member's like. Safe to repeat.</summary>
        void SetLike(int bookId, int userId, bool liked);

        // ---- Comments ----

        /// <summary>Oldest first.</summary>
        IReadOnlyList<BookComment> GetComments(int bookId);

        BookComment? GetComment(int id);

        BookComment AddComment(BookComment comment);

        void DeleteComment(int id);
    }

    internal static class LikePattern
    {
        /// <summary>"%text%" with LIKE's wildcards escaped (using \ as the escape character).</summary>
        public static string Contains(string text) =>
            "%" + text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_").Replace("[", @"\[") + "%";
    }
}
