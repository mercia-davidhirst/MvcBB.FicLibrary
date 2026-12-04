using System.Data;
using Dapper;
using MvcBB.API.PostgreSql;

namespace MvcBB.FicLibrary.Api
{
    // Column names map to properties via Dapper.DefaultTypeMap.MatchNamesWithUnderscores,
    // which core's PostgreSQL provider turns on.
    public class PostgreSqlFicLibraryRepository : IFicLibraryRepository
    {
        private const string BookSelect = @"
            SELECT b.id, b.author_user_id, u.username AS author_username, b.title, b.description, b.image_file_name,
                   b.is_published, b.published_at, b.created_at, b.updated_at,
                   (SELECT COUNT(*)::int FROM public.mod_ficlibrary_chapters ch WHERE ch.book_id = b.id) AS chapter_count,
                   (SELECT COUNT(*)::int FROM public.mod_ficlibrary_chapters ch WHERE ch.book_id = b.id AND ch.is_published) AS published_chapter_count,
                   (SELECT COUNT(*)::int FROM public.mod_ficlibrary_likes l WHERE l.book_id = b.id) AS like_count,
                   (SELECT COUNT(*)::int FROM public.mod_ficlibrary_comments c WHERE c.book_id = b.id) AS comment_count
            FROM public.mod_ficlibrary_books b
            INNER JOIN public.users u ON u.id = b.author_user_id";

        private const string ChapterSelect = @"
            SELECT ch.id, ch.book_id, ch.title, ch.chapter_number, ch.position, ch.is_published, ch.published_at, ch.created_at, ch.updated_at,
                   (SELECT COUNT(*)::int FROM public.mod_ficlibrary_pages p WHERE p.chapter_id = ch.id) AS page_count
            FROM public.mod_ficlibrary_chapters ch";

        private const string CommentSelect = @"
            SELECT c.id, c.book_id, c.user_id, u.username, c.content, c.created_at
            FROM public.mod_ficlibrary_comments c
            INNER JOIN public.users u ON u.id = c.user_id";

        private const string Now = "(NOW() AT TIME ZONE 'utc')";

        private readonly IPostgreSqlConnectionFactory _connectionFactory;

        public PostgreSqlFicLibraryRepository(IPostgreSqlConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        // ---- Books ----

        public PagedBooks SearchPublished(string? query, BookSearchField field, int? authorUserId, int page, int pageSize)
        {
            var parameters = new
            {
                Pattern = string.IsNullOrWhiteSpace(query) ? null : LikePattern.Contains(query.Trim()),
                SearchTitle = field != BookSearchField.Author,
                SearchAuthor = field != BookSearchField.Title,
                AuthorUserId = authorUserId,
                Skip = (page - 1) * pageSize,
                Take = pageSize
            };

            const string where = @"
                WHERE b.is_published
                  AND (@AuthorUserId::int IS NULL OR b.author_user_id = @AuthorUserId::int)
                  AND (@Pattern::text IS NULL
                       OR (@SearchTitle AND b.title ILIKE @Pattern::text ESCAPE '\')
                       OR (@SearchAuthor AND u.username ILIKE @Pattern::text ESCAPE '\'))";

            using var connection = _connectionFactory.CreateConnection();
            var items = connection.Query<Book>(BookSelect + where + @"
                ORDER BY b.updated_at DESC, b.id DESC
                OFFSET @Skip LIMIT @Take", parameters).ToList();
            var total = connection.ExecuteScalar<int>(@"
                SELECT COUNT(*)::int FROM public.mod_ficlibrary_books b
                INNER JOIN public.users u ON u.id = b.author_user_id" + where, parameters);

            return new PagedBooks { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
        }

        public IReadOnlyList<Book> GetByAuthor(int authorUserId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<Book>(BookSelect + @"
                WHERE b.author_user_id = @AuthorUserId
                ORDER BY b.updated_at DESC, b.id DESC", new { AuthorUserId = authorUserId }).ToList();
        }

        public PagedBooks GetOthersDrafts(int exceptUserId, int page, int pageSize)
        {
            const string where = " WHERE NOT b.is_published AND b.author_user_id <> @ExceptUserId";
            var parameters = new { ExceptUserId = exceptUserId, Skip = (page - 1) * pageSize, Take = pageSize };

            using var connection = _connectionFactory.CreateConnection();
            var items = connection.Query<Book>(BookSelect + where + @"
                ORDER BY b.updated_at DESC, b.id DESC
                OFFSET @Skip LIMIT @Take", parameters).ToList();
            var total = connection.ExecuteScalar<int>(
                "SELECT COUNT(*)::int FROM public.mod_ficlibrary_books b" + where, parameters);

            return new PagedBooks { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
        }

        public Book? GetBook(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<Book>(BookSelect + " WHERE b.id = @Id", new { Id = id });
        }

        public bool ImageInUse(string imageFileName, int? exceptBookId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.ExecuteScalar<int>(@"
                SELECT COUNT(*)::int FROM public.mod_ficlibrary_books
                WHERE image_file_name = @ImageFileName AND (@ExceptId::int IS NULL OR id <> @ExceptId::int)",
                new { ImageFileName = imageFileName, ExceptId = exceptBookId }) > 0;
        }

        public Book AddBook(Book book)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>($@"
                INSERT INTO public.mod_ficlibrary_books (author_user_id, title, description, image_file_name, is_published, created_at, updated_at)
                VALUES (@AuthorUserId, @Title, @Description, @ImageFileName, FALSE, {Now}, {Now})
                RETURNING id",
                new { book.AuthorUserId, book.Title, book.Description, book.ImageFileName });
            return GetBook(id)!;
        }

        public void UpdateBook(Book book)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute($@"
                UPDATE public.mod_ficlibrary_books
                SET title = @Title, description = @Description, image_file_name = @ImageFileName,
                    updated_at = CASE WHEN is_published THEN {Now} ELSE updated_at END
                WHERE id = @Id",
                new { book.Id, book.Title, book.Description, book.ImageFileName });
        }

        public void SetBookPublished(int id, bool isPublished, bool includeChapters)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            connection.Execute($@"
                UPDATE public.mod_ficlibrary_books
                SET is_published = @IsPublished,
                    published_at = CASE WHEN @IsPublished AND published_at IS NULL THEN {Now} ELSE published_at END,
                    updated_at = CASE WHEN @IsPublished THEN {Now} ELSE updated_at END
                WHERE id = @Id", new { Id = id, IsPublished = isPublished }, transaction);

            if (isPublished && includeChapters)
            {
                connection.Execute($@"
                    UPDATE public.mod_ficlibrary_chapters
                    SET is_published = TRUE, published_at = COALESCE(published_at, {Now})
                    WHERE book_id = @Id AND NOT is_published", new { Id = id }, transaction);
            }
            transaction.Commit();
        }

        public void TouchBook(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute($"UPDATE public.mod_ficlibrary_books SET updated_at = {Now} WHERE id = @Id", new { Id = id });
        }

        public void DeleteBook(int id)
        {
            // Chapters (and their pages), likes and comments go by cascade.
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM public.mod_ficlibrary_books WHERE id = @Id", new { Id = id });
        }

        // ---- Chapters ----

        public IReadOnlyList<Chapter> GetChapters(int bookId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<Chapter>(ChapterSelect + " WHERE ch.book_id = @BookId ORDER BY ch.position, ch.id",
                new { BookId = bookId }).ToList();
        }

        public Chapter? GetChapter(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<Chapter>(ChapterSelect + " WHERE ch.id = @Id", new { Id = id });
        }

        public Chapter AddChapter(Chapter chapter)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            // Lock the book row so two quick adds can't take the same position.
            connection.Execute("SELECT id FROM public.mod_ficlibrary_books WHERE id = @BookId FOR UPDATE", new { chapter.BookId }, transaction);
            var id = connection.QuerySingle<int>($@"
                INSERT INTO public.mod_ficlibrary_chapters (book_id, title, chapter_number, position, is_published, created_at, updated_at)
                SELECT @BookId, @Title, @ChapterNumber,
                       COALESCE((SELECT MAX(position) FROM public.mod_ficlibrary_chapters WHERE book_id = @BookId), 0) + 1,
                       FALSE, {Now}, {Now}
                RETURNING id",
                new { chapter.BookId, chapter.Title, chapter.ChapterNumber }, transaction);
            transaction.Commit();
            return GetChapter(id)!;
        }

        public void UpdateChapter(Chapter chapter)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute($@"
                UPDATE public.mod_ficlibrary_chapters
                SET title = @Title, chapter_number = @ChapterNumber, updated_at = {Now}
                WHERE id = @Id", new { chapter.Id, chapter.Title, chapter.ChapterNumber });
        }

        public void SetChapterPublished(int id, bool isPublished)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute($@"
                UPDATE public.mod_ficlibrary_chapters
                SET is_published = @IsPublished,
                    published_at = CASE WHEN @IsPublished THEN COALESCE(published_at, {Now}) ELSE published_at END,
                    updated_at = {Now}
                WHERE id = @Id", new { Id = id, IsPublished = isPublished });
        }

        public bool MoveChapter(int id, int direction) =>
            Swap("public.mod_ficlibrary_chapters", "book_id", id, direction);

        public void DeleteChapter(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM public.mod_ficlibrary_chapters WHERE id = @Id", new { Id = id });
        }

        // ---- Pages ----

        public IReadOnlyList<Page> GetPages(int chapterId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<Page>(@"
                SELECT id, chapter_id, position, LENGTH(content) AS length, created_at, updated_at
                FROM public.mod_ficlibrary_pages
                WHERE chapter_id = @ChapterId
                ORDER BY position, id", new { ChapterId = chapterId }).ToList();
        }

        public Page? GetPage(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<Page>(@"
                SELECT id, chapter_id, position, content, LENGTH(content) AS length, created_at, updated_at
                FROM public.mod_ficlibrary_pages WHERE id = @Id", new { Id = id });
        }

        public Page AddPage(Page page)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            connection.Execute("SELECT id FROM public.mod_ficlibrary_chapters WHERE id = @ChapterId FOR UPDATE", new { page.ChapterId }, transaction);
            var id = connection.QuerySingle<int>($@"
                INSERT INTO public.mod_ficlibrary_pages (chapter_id, position, content, created_at, updated_at)
                SELECT @ChapterId,
                       COALESCE((SELECT MAX(position) FROM public.mod_ficlibrary_pages WHERE chapter_id = @ChapterId), 0) + 1,
                       @Content, {Now}, {Now}
                RETURNING id",
                new { page.ChapterId, page.Content }, transaction);
            transaction.Commit();
            return GetPage(id)!;
        }

        public void UpdatePage(Page page)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute($"UPDATE public.mod_ficlibrary_pages SET content = @Content, updated_at = {Now} WHERE id = @Id",
                new { page.Id, page.Content });
        }

        public bool MovePage(int id, int direction) =>
            Swap("public.mod_ficlibrary_pages", "chapter_id", id, direction);

        public void DeletePage(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM public.mod_ficlibrary_pages WHERE id = @Id", new { Id = id });
        }

        // ---- Likes ----

        public bool HasLiked(int bookId, int userId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.ExecuteScalar<int>(
                "SELECT COUNT(*)::int FROM public.mod_ficlibrary_likes WHERE book_id = @BookId AND user_id = @UserId",
                new { BookId = bookId, UserId = userId }) > 0;
        }

        public void SetLike(int bookId, int userId, bool liked)
        {
            using var connection = _connectionFactory.CreateConnection();
            if (liked)
            {
                connection.Execute($@"
                    INSERT INTO public.mod_ficlibrary_likes (book_id, user_id, created_at)
                    VALUES (@BookId, @UserId, {Now})
                    ON CONFLICT (book_id, user_id) DO NOTHING",
                    new { BookId = bookId, UserId = userId });
            }
            else
            {
                connection.Execute("DELETE FROM public.mod_ficlibrary_likes WHERE book_id = @BookId AND user_id = @UserId",
                    new { BookId = bookId, UserId = userId });
            }
        }

        // ---- Comments ----

        public IReadOnlyList<BookComment> GetComments(int bookId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<BookComment>(CommentSelect + " WHERE c.book_id = @BookId ORDER BY c.created_at, c.id",
                new { BookId = bookId }).ToList();
        }

        public BookComment? GetComment(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<BookComment>(CommentSelect + " WHERE c.id = @Id", new { Id = id });
        }

        public BookComment AddComment(BookComment comment)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>($@"
                INSERT INTO public.mod_ficlibrary_comments (book_id, user_id, content, created_at)
                VALUES (@BookId, @UserId, @Content, {Now})
                RETURNING id",
                new { comment.BookId, comment.UserId, comment.Content });
            return GetComment(id)!;
        }

        public void DeleteComment(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM public.mod_ficlibrary_comments WHERE id = @Id", new { Id = id });
        }

        // Swaps a row's position with its nearest neighbour in the same parent.
        // Table and column names are constants from this class, never input.
        private bool Swap(string table, string parentColumn, int id, int direction)
        {
            if (direction is not (-1 or 1)) return false;

            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            var row = connection.QuerySingleOrDefault<PositionRow>(
                $"SELECT {parentColumn} AS parent_id, id, position FROM {table} WHERE id = @Id FOR UPDATE", new { Id = id }, transaction);
            if (row == null) return false;

            var neighbourSql = direction < 0
                ? $"SELECT {parentColumn} AS parent_id, id, position FROM {table} WHERE {parentColumn} = @ParentId AND (position < @Position OR (position = @Position AND id < @Id)) ORDER BY position DESC, id DESC LIMIT 1 FOR UPDATE"
                : $"SELECT {parentColumn} AS parent_id, id, position FROM {table} WHERE {parentColumn} = @ParentId AND (position > @Position OR (position = @Position AND id > @Id)) ORDER BY position, id LIMIT 1 FOR UPDATE";
            var other = connection.QuerySingleOrDefault<PositionRow>(
                neighbourSql, new { row.ParentId, row.Position, Id = id }, transaction);
            if (other == null) return false;

            var (newCurrent, newOther) = PositionRow.Swapped(row, other, direction);
            connection.Execute($"UPDATE {table} SET position = @Position WHERE id = @Id", new { Position = newCurrent, Id = id }, transaction);
            connection.Execute($"UPDATE {table} SET position = @Position WHERE id = @Id", new { Position = newOther, Id = other.Id }, transaction);
            transaction.Commit();
            return true;
        }
    }
}
