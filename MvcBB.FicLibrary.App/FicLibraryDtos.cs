using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace MvcBB.FicLibrary.App
{
    // Mirrors the shapes returned/accepted by MvcBB.FicLibrary.Api - duplicated
    // rather than shared, since a mod's two tiers share nothing beyond
    // MvcBB.ModKit and MvcBB.Shared.

    /// <summary>Size limits. Must match the API's FicLibraryLimits.</summary>
    public static class FicLibraryLimits
    {
        public const int TitleLength = 200;
        public const int DescriptionLength = 4000;
        public const int PageLength = 100_000;
        public const int CommentLength = 2000;
        public const int MaxChapterNumber = 100_000;
    }

    public class BookDto
    {
        public int Id { get; set; }
        public int AuthorUserId { get; set; }
        public string AuthorUsername { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string? ImageFileName { get; set; }
        public bool IsPublished { get; set; }
        public DateTime? PublishedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public int ChapterCount { get; set; }
        public int PublishedChapterCount { get; set; }
        public int LikeCount { get; set; }
        public int CommentCount { get; set; }

        /// <summary>Where the App serves the cover image, or null when there isn't one.</summary>
        public string? ImageUrl => ImageFileName == null ? null : BookImageStorageService.UrlPrefix + ImageFileName;
    }

    public class ChapterDto
    {
        public int Id { get; set; }
        public int BookId { get; set; }
        public string Title { get; set; } = string.Empty;
        public int? ChapterNumber { get; set; }
        public int Position { get; set; }
        public bool IsPublished { get; set; }
        public DateTime? PublishedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public int PageCount { get; set; }

        /// <summary>"Chapter 3: The Storm", or just the title when there's no number.</summary>
        public string DisplayTitle => ChapterNumber is int n ? $"Chapter {n}: {Title}" : Title;
    }

    public class PageDto
    {
        public int Id { get; set; }
        public int ChapterId { get; set; }
        public int Position { get; set; }
        public string Content { get; set; } = string.Empty;
        public int Length { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class CommentDto
    {
        public int Id { get; set; }
        public int BookId { get; set; }
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public bool CanDelete { get; set; }
    }

    public class PagedBooksDto
    {
        public List<BookDto> Items { get; set; } = new();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
        public int TotalPages => PageSize <= 0 ? 0 : (TotalCount + PageSize - 1) / PageSize;
    }

    public class BookPermissionsDto
    {
        public bool IsAuthor { get; set; }
        public bool CanEdit { get; set; }
        public bool CanDelete { get; set; }
        public bool CanPublish { get; set; }
        public bool CanUnpublish { get; set; }
        public bool CanLike { get; set; }
        public bool CanComment { get; set; }
    }

    public class BookDetailsDto
    {
        public BookDto Book { get; set; } = new();
        public List<ChapterDto> Chapters { get; set; } = new();
        public List<CommentDto> Comments { get; set; } = new();
        public bool LikedByCurrentUser { get; set; }
        public BookPermissionsDto Permissions { get; set; } = new();
    }

    public class ChapterDetailsDto
    {
        public BookDto Book { get; set; } = new();
        public ChapterDto Chapter { get; set; } = new();
        public List<PageDto> Pages { get; set; } = new();
        public PageDto? CurrentPage { get; set; }
        public int CurrentPageNumber { get; set; }
        public int? PreviousChapterId { get; set; }
        public int? NextChapterId { get; set; }
        public BookPermissionsDto Permissions { get; set; } = new();
    }

    /// <summary>Search field values, matching the API's BookSearchField.</summary>
    public enum BookSearchField
    {
        TitleOrAuthor = 0,
        Title = 1,
        Author = 2
    }

    /// <summary>The library index page.</summary>
    public class LibraryIndexModel
    {
        public PagedBooksDto Results { get; set; } = new();
        public IReadOnlyList<BookDto> MyBooks { get; set; } = Array.Empty<BookDto>();

        /// <summary>Other authors' drafts. Only loaded for Administrators (null otherwise).</summary>
        public PagedBooksDto? OthersDrafts { get; set; }
        public string? Query { get; set; }
        public BookSearchField By { get; set; }
        public int? AuthorId { get; set; }
        public string? AuthorName { get; set; }
    }

    // ---- Forms ----

    public class BookFormModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Please give the book a title.")]
        [StringLength(FicLibraryLimits.TitleLength, ErrorMessage = "The title must be 200 characters or fewer.")]
        public string Title { get; set; } = string.Empty;

        [Required(ErrorMessage = "Please give the book a description.")]
        [StringLength(FicLibraryLimits.DescriptionLength, ErrorMessage = "The description must be 4000 characters or fewer.")]
        public string Description { get; set; } = string.Empty;

        [Display(Name = "Cover image (optional)")]
        public IFormFile? Image { get; set; }

        [Display(Name = "Remove the current image")]
        public bool RemoveImage { get; set; }

        /// <summary>Shown on the edit page only; never trusted from the post.</summary>
        public string? CurrentImageUrl { get; set; }
    }

    public class ChapterFormModel
    {
        public int Id { get; set; }
        public int BookId { get; set; }

        /// <summary>For the page heading only; never trusted from the post.</summary>
        public string? BookTitle { get; set; }

        [Required(ErrorMessage = "Please give the chapter a title.")]
        [StringLength(FicLibraryLimits.TitleLength, ErrorMessage = "The title must be 200 characters or fewer.")]
        public string Title { get; set; } = string.Empty;

        [Display(Name = "Chapter number (optional)")]
        [Range(0, FicLibraryLimits.MaxChapterNumber, ErrorMessage = "The chapter number must be between 0 and 100000.")]
        public int? ChapterNumber { get; set; }
    }

    public class PageFormModel
    {
        public int Id { get; set; }
        public int ChapterId { get; set; }

        /// <summary>For the page heading only; never trusted from the post.</summary>
        public string? BookTitle { get; set; }
        public string? ChapterTitle { get; set; }

        [Required(ErrorMessage = "The page is empty.")]
        [StringLength(FicLibraryLimits.PageLength, ErrorMessage = "A page can hold up to 100,000 characters. Split longer text over more pages.")]
        public string Content { get; set; } = string.Empty;
    }
}
