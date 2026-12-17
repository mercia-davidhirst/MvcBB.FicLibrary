using System.Data;
using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MvcBB.ModKit;

namespace MvcBB.FicLibrary.Api
{
    public class FicLibraryMod : IApiMod
    {
        public const string ModId = "ficlibrary";

        public string Id => ModId;
        public string Name => "Fic Library";
        public string Version => "1.1.1";

        // Uses core's view slots (home page and profile), added in ModKit 1.1.0.
        public string MinCoreVersion => "1.1.1";
        public string? MaxCoreVersion => null;
        public string? MinAppVersion => "1.6.3";

        public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        {
            var dataProvider = configuration["DataProvider"] ?? "InMemory";
            switch (dataProvider)
            {
                case "Sql":
                    services.AddScoped<IFicLibraryRepository, SqlFicLibraryRepository>();
                    break;
                case "PostgreSql":
                    services.AddScoped<IFicLibraryRepository, PostgreSqlFicLibraryRepository>();
                    break;
                default:
                    services.AddSingleton<FicLibraryInMemoryStore>();
                    services.AddSingleton<IFicLibraryRepository, InMemoryFicLibraryRepository>();
                    break;
            }
        }

        public async Task InstallAsync(IModInstallContext context)
        {
            switch (context.DataProvider)
            {
                case "Sql":
                    await InstallSqlServerAsync(context.GetConnection()
                        ?? throw new InvalidOperationException("Expected a SQL Server connection."));
                    break;
                case "PostgreSql":
                    await InstallPostgreSqlAsync(context.GetConnection()
                        ?? throw new InvalidOperationException("Expected a PostgreSQL connection."));
                    break;
                default:
                    // InMemory has no database to install into - FicLibraryInMemoryStore starts empty.
                    break;
            }
        }

        // Author and commenter columns reference core's Users table without a
        // cascade: core anonymizes accounts rather than deleting them, so a
        // member's books and comments stay put. Everything inside a book
        // cascades from the book row, so deleting a book is one statement.

        internal const string SqlServerScript = @"
IF OBJECT_ID('dbo.Mod_FicLibrary_Books') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_FicLibrary_Books
    (
        Id            INT IDENTITY(1,1) NOT NULL,
        AuthorUserId  INT                NOT NULL,
        Title         NVARCHAR(200)      NOT NULL,
        Description   NVARCHAR(4000)     NOT NULL,
        ImageFileName NVARCHAR(100)      NULL,
        IsPublished   BIT                NOT NULL CONSTRAINT DF_Mod_FicLibrary_Books_IsPublished DEFAULT (0),
        PublishedAt   DATETIME2(3)       NULL,
        CreatedAt     DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_FicLibrary_Books_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt     DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_FicLibrary_Books_UpdatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_Mod_FicLibrary_Books PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_Mod_FicLibrary_Books_Author FOREIGN KEY (AuthorUserId) REFERENCES dbo.Users (Id)
    );

    CREATE NONCLUSTERED INDEX IX_Mod_FicLibrary_Books_Published_UpdatedAt ON dbo.Mod_FicLibrary_Books (IsPublished, UpdatedAt DESC);
    CREATE NONCLUSTERED INDEX IX_Mod_FicLibrary_Books_AuthorUserId ON dbo.Mod_FicLibrary_Books (AuthorUserId);
    CREATE UNIQUE NONCLUSTERED INDEX UX_Mod_FicLibrary_Books_ImageFileName ON dbo.Mod_FicLibrary_Books (ImageFileName) WHERE ImageFileName IS NOT NULL;
END;

IF OBJECT_ID('dbo.Mod_FicLibrary_Chapters') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_FicLibrary_Chapters
    (
        Id            INT IDENTITY(1,1) NOT NULL,
        BookId        INT                NOT NULL,
        Title         NVARCHAR(200)      NOT NULL,
        ChapterNumber INT                NULL,
        Position      INT                NOT NULL,
        IsPublished   BIT                NOT NULL CONSTRAINT DF_Mod_FicLibrary_Chapters_IsPublished DEFAULT (0),
        PublishedAt   DATETIME2(3)       NULL,
        CreatedAt     DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_FicLibrary_Chapters_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt     DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_FicLibrary_Chapters_UpdatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_Mod_FicLibrary_Chapters PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_Mod_FicLibrary_Chapters_Book FOREIGN KEY (BookId) REFERENCES dbo.Mod_FicLibrary_Books (Id) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX IX_Mod_FicLibrary_Chapters_BookId_Position ON dbo.Mod_FicLibrary_Chapters (BookId, Position);
END;

IF OBJECT_ID('dbo.Mod_FicLibrary_Pages') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_FicLibrary_Pages
    (
        Id        INT IDENTITY(1,1) NOT NULL,
        ChapterId INT                NOT NULL,
        Position  INT                NOT NULL,
        Content   NVARCHAR(MAX)      NOT NULL,
        CreatedAt DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_FicLibrary_Pages_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_FicLibrary_Pages_UpdatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_Mod_FicLibrary_Pages PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_Mod_FicLibrary_Pages_Chapter FOREIGN KEY (ChapterId) REFERENCES dbo.Mod_FicLibrary_Chapters (Id) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX IX_Mod_FicLibrary_Pages_ChapterId_Position ON dbo.Mod_FicLibrary_Pages (ChapterId, Position);
END;

IF OBJECT_ID('dbo.Mod_FicLibrary_Likes') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_FicLibrary_Likes
    (
        BookId    INT          NOT NULL,
        UserId    INT          NOT NULL,
        CreatedAt DATETIME2(3) NOT NULL CONSTRAINT DF_Mod_FicLibrary_Likes_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_Mod_FicLibrary_Likes PRIMARY KEY CLUSTERED (BookId, UserId),
        CONSTRAINT FK_Mod_FicLibrary_Likes_Book FOREIGN KEY (BookId) REFERENCES dbo.Mod_FicLibrary_Books (Id) ON DELETE CASCADE,
        CONSTRAINT FK_Mod_FicLibrary_Likes_User FOREIGN KEY (UserId) REFERENCES dbo.Users (Id)
    );
END;

IF OBJECT_ID('dbo.Mod_FicLibrary_Comments') IS NULL
BEGIN
    CREATE TABLE dbo.Mod_FicLibrary_Comments
    (
        Id        INT IDENTITY(1,1) NOT NULL,
        BookId    INT                NOT NULL,
        UserId    INT                NOT NULL,
        Content   NVARCHAR(2000)     NOT NULL,
        CreatedAt DATETIME2(3)       NOT NULL CONSTRAINT DF_Mod_FicLibrary_Comments_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_Mod_FicLibrary_Comments PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_Mod_FicLibrary_Comments_Book FOREIGN KEY (BookId) REFERENCES dbo.Mod_FicLibrary_Books (Id) ON DELETE CASCADE,
        CONSTRAINT FK_Mod_FicLibrary_Comments_User FOREIGN KEY (UserId) REFERENCES dbo.Users (Id)
    );

    CREATE NONCLUSTERED INDEX IX_Mod_FicLibrary_Comments_BookId ON dbo.Mod_FicLibrary_Comments (BookId, CreatedAt);
END;";

        internal const string PostgreSqlScript = @"
CREATE TABLE IF NOT EXISTS public.mod_ficlibrary_books
(
    id              INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    author_user_id  INTEGER       NOT NULL REFERENCES public.users (id),
    title           VARCHAR(200)  NOT NULL,
    description     VARCHAR(4000) NOT NULL,
    image_file_name VARCHAR(100)  NULL,
    is_published    BOOLEAN       NOT NULL DEFAULT FALSE,
    published_at    TIMESTAMP(3)  NULL,
    created_at      TIMESTAMP(3)  NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc'),
    updated_at      TIMESTAMP(3)  NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc')
);

CREATE INDEX IF NOT EXISTS ix_mod_ficlibrary_books_published_updated_at ON public.mod_ficlibrary_books (is_published, updated_at DESC);
CREATE INDEX IF NOT EXISTS ix_mod_ficlibrary_books_author_user_id ON public.mod_ficlibrary_books (author_user_id);
CREATE UNIQUE INDEX IF NOT EXISTS ux_mod_ficlibrary_books_image_file_name ON public.mod_ficlibrary_books (image_file_name);

CREATE TABLE IF NOT EXISTS public.mod_ficlibrary_chapters
(
    id             INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    book_id        INTEGER      NOT NULL REFERENCES public.mod_ficlibrary_books (id) ON DELETE CASCADE,
    title          VARCHAR(200) NOT NULL,
    chapter_number INTEGER      NULL,
    position       INTEGER      NOT NULL,
    is_published   BOOLEAN      NOT NULL DEFAULT FALSE,
    published_at   TIMESTAMP(3) NULL,
    created_at     TIMESTAMP(3) NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc'),
    updated_at     TIMESTAMP(3) NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc')
);

CREATE INDEX IF NOT EXISTS ix_mod_ficlibrary_chapters_book_id_position ON public.mod_ficlibrary_chapters (book_id, position);

CREATE TABLE IF NOT EXISTS public.mod_ficlibrary_pages
(
    id         INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    chapter_id INTEGER      NOT NULL REFERENCES public.mod_ficlibrary_chapters (id) ON DELETE CASCADE,
    position   INTEGER      NOT NULL,
    content    TEXT         NOT NULL,
    created_at TIMESTAMP(3) NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc'),
    updated_at TIMESTAMP(3) NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc')
);

CREATE INDEX IF NOT EXISTS ix_mod_ficlibrary_pages_chapter_id_position ON public.mod_ficlibrary_pages (chapter_id, position);

CREATE TABLE IF NOT EXISTS public.mod_ficlibrary_likes
(
    book_id    INTEGER      NOT NULL REFERENCES public.mod_ficlibrary_books (id) ON DELETE CASCADE,
    user_id    INTEGER      NOT NULL REFERENCES public.users (id),
    created_at TIMESTAMP(3) NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc'),
    PRIMARY KEY (book_id, user_id)
);

CREATE TABLE IF NOT EXISTS public.mod_ficlibrary_comments
(
    id         INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    book_id    INTEGER       NOT NULL REFERENCES public.mod_ficlibrary_books (id) ON DELETE CASCADE,
    user_id    INTEGER       NOT NULL REFERENCES public.users (id),
    content    VARCHAR(2000) NOT NULL,
    created_at TIMESTAMP(3)  NOT NULL DEFAULT (NOW() AT TIME ZONE 'utc')
);

CREATE INDEX IF NOT EXISTS ix_mod_ficlibrary_comments_book_id ON public.mod_ficlibrary_comments (book_id, created_at);";

        private static Task InstallSqlServerAsync(IDbConnection connection) => connection.ExecuteAsync(SqlServerScript);

        private static Task InstallPostgreSqlAsync(IDbConnection connection) => connection.ExecuteAsync(PostgreSqlScript);
    }
}
