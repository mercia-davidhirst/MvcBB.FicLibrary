namespace MvcBB.FicLibrary.Api
{
    /// <summary>
    /// Who may see and do what. Pure rules, no data access, so every endpoint
    /// applies them the same way (and they can be tested on their own).
    ///
    /// - A draft book, and everything in it, is visible only to its author and
    ///   Administrators.
    /// - In a published book, readers see only the published chapters.
    /// - Only the author edits, adds to, reorders or publishes their book.
    /// - The author or an Administrator can delete anything in a book, and can
    ///   move a book or chapter back to draft.
    /// - Any signed-in member except the author can like a published book.
    /// - Any signed-in member can comment on a published book. A comment can be
    ///   deleted by whoever wrote it or by an Administrator.
    /// </summary>
    public static class FicLibraryAccess
    {
        public static bool IsAuthor(Book book, int viewerId) => book.AuthorUserId == viewerId;

        public static bool CanViewBook(Book book, int viewerId, bool isAdmin) =>
            book.IsPublished || isAdmin || IsAuthor(book, viewerId);

        public static bool CanViewChapter(Book book, Chapter chapter, int viewerId, bool isAdmin) =>
            isAdmin || IsAuthor(book, viewerId) || (book.IsPublished && chapter.IsPublished);

        public static bool CanEdit(Book book, int viewerId) => IsAuthor(book, viewerId);

        public static bool CanDelete(Book book, int viewerId, bool isAdmin) => isAdmin || IsAuthor(book, viewerId);

        public static bool CanUnpublish(Book book, int viewerId, bool isAdmin) => isAdmin || IsAuthor(book, viewerId);

        public static bool CanLike(Book book, int viewerId) => book.IsPublished && !IsAuthor(book, viewerId);

        public static bool CanComment(Book book) => book.IsPublished;

        public static bool CanDeleteComment(BookComment comment, int viewerId, bool isAdmin) =>
            isAdmin || comment.UserId == viewerId;

        public static BookPermissions For(Book book, int viewerId, bool isAdmin) => new()
        {
            IsAuthor = IsAuthor(book, viewerId),
            CanEdit = CanEdit(book, viewerId),
            CanDelete = CanDelete(book, viewerId, isAdmin),
            CanPublish = CanEdit(book, viewerId),
            CanUnpublish = CanUnpublish(book, viewerId, isAdmin),
            CanLike = CanLike(book, viewerId),
            CanComment = CanComment(book)
        };
    }
}
