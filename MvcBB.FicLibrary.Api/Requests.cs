using System.ComponentModel.DataAnnotations;

namespace MvcBB.FicLibrary.Api
{
    /// <summary>Size limits shared by the API's validation and the database columns.</summary>
    public static class FicLibraryLimits
    {
        public const int TitleLength = 200;
        public const int DescriptionLength = 4000;

        /// <summary>
        /// One page's text. The column is NVARCHAR(MAX) / TEXT, so this is a
        /// reading-comfort and request-size limit rather than a storage one:
        /// a long chapter is split over several pages.
        /// </summary>
        public const int PageLength = 100_000;

        public const int CommentLength = 2000;
        public const int MaxChapterNumber = 100_000;
    }

    public class SaveBookRequest
    {
        [Required, StringLength(FicLibraryLimits.TitleLength, MinimumLength = 1)]
        public string Title { get; set; } = string.Empty;

        [Required, StringLength(FicLibraryLimits.DescriptionLength, MinimumLength = 1)]
        public string Description { get; set; } = string.Empty;

        [RegularExpression(BookImageFile.Pattern, ErrorMessage = "Invalid image file name.")]
        public string? ImageFileName { get; set; }
    }

    public class SetBookPublishedRequest
    {
        public bool IsPublished { get; set; }

        /// <summary>When publishing: also publish every draft chapter.</summary>
        public bool IncludeChapters { get; set; }
    }

    public class SaveChapterRequest
    {
        [Required, StringLength(FicLibraryLimits.TitleLength, MinimumLength = 1)]
        public string Title { get; set; } = string.Empty;

        [Range(0, FicLibraryLimits.MaxChapterNumber)]
        public int? ChapterNumber { get; set; }
    }

    public class SetPublishedRequest
    {
        public bool IsPublished { get; set; }
    }

    public class MoveRequest
    {
        /// <summary>-1 moves earlier, +1 moves later.</summary>
        [Range(-1, 1)]
        public int Direction { get; set; }
    }

    public class SavePageRequest
    {
        [Required, StringLength(FicLibraryLimits.PageLength, MinimumLength = 1)]
        public string Content { get; set; } = string.Empty;
    }

    public class AddCommentRequest
    {
        [Required, StringLength(FicLibraryLimits.CommentLength, MinimumLength = 1)]
        public string Content { get; set; } = string.Empty;
    }
}
