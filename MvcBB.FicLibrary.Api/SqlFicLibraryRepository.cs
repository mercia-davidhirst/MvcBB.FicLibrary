using System.Data;
using Dapper;
using MvcBB.API.SQL;

namespace MvcBB.FicLibrary.Api
{
    public class SqlFicLibraryRepository : IFicLibraryRepository
    {
        private const string BookSelect = @"
            SELECT b.Id, b.AuthorUserId, u.Username AS AuthorUsername, b.Title, b.Description, b.ImageFileName,
                   b.IsPublished, b.PublishedAt, b.CreatedAt, b.UpdatedAt,
                   (SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Chapters ch WHERE ch.BookId = b.Id) AS ChapterCount,
                   (SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Chapters ch WHERE ch.BookId = b.Id AND ch.IsPublished = 1) AS PublishedChapterCount,
                   (SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Likes l WHERE l.BookId = b.Id) AS LikeCount,
                   (SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Comments c WHERE c.BookId = b.Id) AS CommentCount
            FROM dbo.Mod_FicLibrary_Books b
            INNER JOIN dbo.Users u ON u.Id = b.AuthorUserId";

        private const string ChapterSelect = @"
            SELECT ch.Id, ch.BookId, ch.Title, ch.ChapterNumber, ch.Position, ch.IsPublished, ch.PublishedAt, ch.CreatedAt, ch.UpdatedAt,
                   (SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Pages p WHERE p.ChapterId = ch.Id) AS PageCount
            FROM dbo.Mod_FicLibrary_Chapters ch";

        private const string CommentSelect = @"
            SELECT c.Id, c.BookId, c.UserId, u.Username, c.Content, c.CreatedAt
            FROM dbo.Mod_FicLibrary_Comments c
            INNER JOIN dbo.Users u ON u.Id = c.UserId";

        private readonly ISqlConnectionFactory _connectionFactory;

        public SqlFicLibraryRepository(ISqlConnectionFactory connectionFactory)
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
                WHERE b.IsPublished = 1
                  AND (@AuthorUserId IS NULL OR b.AuthorUserId = @AuthorUserId)
                  AND (@Pattern IS NULL
                       OR (@SearchTitle = 1 AND b.Title LIKE @Pattern ESCAPE '\')
                       OR (@SearchAuthor = 1 AND u.Username LIKE @Pattern ESCAPE '\'))";

            using var connection = _connectionFactory.CreateConnection();
            var items = connection.Query<Book>(BookSelect + where + @"
                ORDER BY b.UpdatedAt DESC, b.Id DESC
                OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY", parameters).ToList();
            var total = connection.ExecuteScalar<int>(@"
                SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Books b
                INNER JOIN dbo.Users u ON u.Id = b.AuthorUserId" + where, parameters);

            return new PagedBooks { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
        }

        public IReadOnlyList<Book> GetByAuthor(int authorUserId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<Book>(BookSelect + @"
                WHERE b.AuthorUserId = @AuthorUserId
                ORDER BY b.UpdatedAt DESC, b.Id DESC", new { AuthorUserId = authorUserId }).ToList();
        }

        public PagedBooks GetOthersDrafts(int exceptUserId, int page, int pageSize)
        {
            const string where = " WHERE b.IsPublished = 0 AND b.AuthorUserId <> @ExceptUserId";
            var parameters = new { ExceptUserId = exceptUserId, Skip = (page - 1) * pageSize, Take = pageSize };

            using var connection = _connectionFactory.CreateConnection();
            var items = connection.Query<Book>(BookSelect + where + @"
                ORDER BY b.UpdatedAt DESC, b.Id DESC
                OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY", parameters).ToList();
            var total = connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Books b" + where, parameters);

            return new PagedBooks { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
        }

        public Book? GetBook(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<Book>(BookSelect + " WHERE b.Id = @Id", new { Id = id });
        }

        public bool ImageInUse(string imageFileName, int? exceptBookId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.ExecuteScalar<int>(@"
                SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Books
                WHERE ImageFileName = @ImageFileName AND (@ExceptId IS NULL OR Id <> @ExceptId)",
                new { ImageFileName = imageFileName, ExceptId = exceptBookId }) > 0;
        }

        public Book AddBook(Book book)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>(@"
                INSERT INTO dbo.Mod_FicLibrary_Books (AuthorUserId, Title, Description, ImageFileName, IsPublished, CreatedAt, UpdatedAt)
                OUTPUT inserted.Id
                VALUES (@AuthorUserId, @Title, @Description, @ImageFileName, 0, SYSUTCDATETIME(), SYSUTCDATETIME())",
                new { book.AuthorUserId, book.Title, book.Description, book.ImageFileName });
            return GetBook(id)!;
        }

        public void UpdateBook(Book book)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute(@"
                UPDATE dbo.Mod_FicLibrary_Books
                SET Title = @Title, Description = @Description, ImageFileName = @ImageFileName,
                    UpdatedAt = CASE WHEN IsPublished = 1 THEN SYSUTCDATETIME() ELSE UpdatedAt END
                WHERE Id = @Id",
                new { book.Id, book.Title, book.Description, book.ImageFileName });
        }

        public void SetBookPublished(int id, bool isPublished, bool includeChapters)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            connection.Execute(@"
                UPDATE dbo.Mod_FicLibrary_Books
                SET IsPublished = @IsPublished,
                    PublishedAt = CASE WHEN @IsPublished = 1 AND PublishedAt IS NULL THEN SYSUTCDATETIME() ELSE PublishedAt END,
                    UpdatedAt = CASE WHEN @IsPublished = 1 THEN SYSUTCDATETIME() ELSE UpdatedAt END
                WHERE Id = @Id", new { Id = id, IsPublished = isPublished }, transaction);

            if (isPublished && includeChapters)
            {
                connection.Execute(@"
                    UPDATE dbo.Mod_FicLibrary_Chapters
                    SET IsPublished = 1, PublishedAt = COALESCE(PublishedAt, SYSUTCDATETIME())
                    WHERE BookId = @Id AND IsPublished = 0", new { Id = id }, transaction);
            }
            transaction.Commit();
        }

        public void TouchBook(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("UPDATE dbo.Mod_FicLibrary_Books SET UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id", new { Id = id });
        }

        public void DeleteBook(int id)
        {
            // Chapters (and their pages), likes and comments go by cascade.
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM dbo.Mod_FicLibrary_Books WHERE Id = @Id", new { Id = id });
        }

        // ---- Chapters ----

        public IReadOnlyList<Chapter> GetChapters(int bookId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<Chapter>(ChapterSelect + " WHERE ch.BookId = @BookId ORDER BY ch.Position, ch.Id",
                new { BookId = bookId }).ToList();
        }

        public Chapter? GetChapter(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<Chapter>(ChapterSelect + " WHERE ch.Id = @Id", new { Id = id });
        }

        public Chapter AddChapter(Chapter chapter)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>(@"
                INSERT INTO dbo.Mod_FicLibrary_Chapters (BookId, Title, ChapterNumber, Position, IsPublished, CreatedAt, UpdatedAt)
                OUTPUT inserted.Id
                SELECT @BookId, @Title, @ChapterNumber,
                       COALESCE((SELECT MAX(Position) FROM dbo.Mod_FicLibrary_Chapters WITH (UPDLOCK, HOLDLOCK) WHERE BookId = @BookId), 0) + 1,
                       0, SYSUTCDATETIME(), SYSUTCDATETIME()",
                new { chapter.BookId, chapter.Title, chapter.ChapterNumber });
            return GetChapter(id)!;
        }

        public void UpdateChapter(Chapter chapter)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute(@"
                UPDATE dbo.Mod_FicLibrary_Chapters
                SET Title = @Title, ChapterNumber = @ChapterNumber, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @Id", new { chapter.Id, chapter.Title, chapter.ChapterNumber });
        }

        public void SetChapterPublished(int id, bool isPublished)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute(@"
                UPDATE dbo.Mod_FicLibrary_Chapters
                SET IsPublished = @IsPublished,
                    PublishedAt = CASE WHEN @IsPublished = 1 THEN COALESCE(PublishedAt, SYSUTCDATETIME()) ELSE PublishedAt END,
                    UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @Id", new { Id = id, IsPublished = isPublished });
        }

        public bool MoveChapter(int id, int direction) =>
            Swap("dbo.Mod_FicLibrary_Chapters", "BookId", id, direction);

        public void DeleteChapter(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM dbo.Mod_FicLibrary_Chapters WHERE Id = @Id", new { Id = id });
        }

        // ---- Pages ----

        public IReadOnlyList<Page> GetPages(int chapterId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<Page>(@"
                SELECT Id, ChapterId, Position, CAST(LEN(Content) AS INT) AS Length, CreatedAt, UpdatedAt
                FROM dbo.Mod_FicLibrary_Pages
                WHERE ChapterId = @ChapterId
                ORDER BY Position, Id", new { ChapterId = chapterId }).ToList();
        }

        public Page? GetPage(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<Page>(@"
                SELECT Id, ChapterId, Position, Content, CAST(LEN(Content) AS INT) AS Length, CreatedAt, UpdatedAt
                FROM dbo.Mod_FicLibrary_Pages WHERE Id = @Id", new { Id = id });
        }

        public Page AddPage(Page page)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>(@"
                INSERT INTO dbo.Mod_FicLibrary_Pages (ChapterId, Position, Content, CreatedAt, UpdatedAt)
                OUTPUT inserted.Id
                SELECT @ChapterId,
                       COALESCE((SELECT MAX(Position) FROM dbo.Mod_FicLibrary_Pages WITH (UPDLOCK, HOLDLOCK) WHERE ChapterId = @ChapterId), 0) + 1,
                       @Content, SYSUTCDATETIME(), SYSUTCDATETIME()",
                new { page.ChapterId, page.Content });
            return GetPage(id)!;
        }

        public void UpdatePage(Page page)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute(@"
                UPDATE dbo.Mod_FicLibrary_Pages SET Content = @Content, UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id",
                new { page.Id, page.Content });
        }

        public bool MovePage(int id, int direction) =>
            Swap("dbo.Mod_FicLibrary_Pages", "ChapterId", id, direction);

        public void DeletePage(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM dbo.Mod_FicLibrary_Pages WHERE Id = @Id", new { Id = id });
        }

        // ---- Likes ----

        public bool HasLiked(int bookId, int userId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM dbo.Mod_FicLibrary_Likes WHERE BookId = @BookId AND UserId = @UserId",
                new { BookId = bookId, UserId = userId }) > 0;
        }

        public void SetLike(int bookId, int userId, bool liked)
        {
            using var connection = _connectionFactory.CreateConnection();
            if (liked)
            {
                connection.Execute(@"
                    INSERT INTO dbo.Mod_FicLibrary_Likes (BookId, UserId, CreatedAt)
                    SELECT @BookId, @UserId, SYSUTCDATETIME()
                    WHERE NOT EXISTS (SELECT 1 FROM dbo.Mod_FicLibrary_Likes WITH (UPDLOCK, HOLDLOCK)
                                      WHERE BookId = @BookId AND UserId = @UserId)",
                    new { BookId = bookId, UserId = userId });
            }
            else
            {
                connection.Execute("DELETE FROM dbo.Mod_FicLibrary_Likes WHERE BookId = @BookId AND UserId = @UserId",
                    new { BookId = bookId, UserId = userId });
            }
        }

        // ---- Comments ----

        public IReadOnlyList<BookComment> GetComments(int bookId)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.Query<BookComment>(CommentSelect + " WHERE c.BookId = @BookId ORDER BY c.CreatedAt, c.Id",
                new { BookId = bookId }).ToList();
        }

        public BookComment? GetComment(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            return connection.QuerySingleOrDefault<BookComment>(CommentSelect + " WHERE c.Id = @Id", new { Id = id });
        }

        public BookComment AddComment(BookComment comment)
        {
            using var connection = _connectionFactory.CreateConnection();
            var id = connection.QuerySingle<int>(@"
                INSERT INTO dbo.Mod_FicLibrary_Comments (BookId, UserId, Content, CreatedAt)
                OUTPUT inserted.Id
                VALUES (@BookId, @UserId, @Content, SYSUTCDATETIME())",
                new { comment.BookId, comment.UserId, comment.Content });
            return GetComment(id)!;
        }

        public void DeleteComment(int id)
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Execute("DELETE FROM dbo.Mod_FicLibrary_Comments WHERE Id = @Id", new { Id = id });
        }

        // Swaps a row's Position with its nearest neighbour in the same parent.
        // Table and column names are constants from this class, never input.
        private bool Swap(string table, string parentColumn, int id, int direction)
        {
            if (direction is not (-1 or 1)) return false;

            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);

            var row = connection.QuerySingleOrDefault<PositionRow>(
                $"SELECT {parentColumn} AS ParentId, Id, Position FROM {table} WITH (UPDLOCK) WHERE Id = @Id", new { Id = id }, transaction);
            if (row == null) return false;

            var neighbourSql = direction < 0
                ? $"SELECT TOP 1 {parentColumn} AS ParentId, Id, Position FROM {table} WITH (UPDLOCK) WHERE {parentColumn} = @ParentId AND (Position < @Position OR (Position = @Position AND Id < @Id)) ORDER BY Position DESC, Id DESC"
                : $"SELECT TOP 1 {parentColumn} AS ParentId, Id, Position FROM {table} WITH (UPDLOCK) WHERE {parentColumn} = @ParentId AND (Position > @Position OR (Position = @Position AND Id > @Id)) ORDER BY Position, Id";
            var other = connection.QuerySingleOrDefault<PositionRow>(
                neighbourSql, new { row.ParentId, row.Position, Id = id }, transaction);
            if (other == null) return false;

            var (newCurrent, newOther) = PositionRow.Swapped(row, other, direction);

            connection.Execute($"UPDATE {table} SET Position = @Position WHERE Id = @Id", new { Position = newCurrent, Id = id }, transaction);
            connection.Execute($"UPDATE {table} SET Position = @Position WHERE Id = @Id", new { Position = newOther, Id = other.Id }, transaction);
            transaction.Commit();
            return true;
        }
    }
}
