namespace GamaEdtech.Data.Dto.Bookmark
{
    using GamaEdtech.Domain.Enumeration;

    /// <summary>A user's saved papers and exams, newest first.</summary>
    public sealed class BookmarkListRequestDto
    {
        public long UserId { get; set; }

        /// <summary>Only this kind; null for both.</summary>
        public BookmarkContentType? ContentType { get; set; }

        public int Page { get; set; } = 1;

        public int PageSize { get; set; } = 20;
    }

    public sealed class BookmarkListDto
    {
        public int Total { get; set; }

        public IReadOnlyList<BookmarkItemDto> Items { get; set; } = [];
    }

    public sealed class BookmarkItemDto
    {
        /// <summary>Paper or Exam.</summary>
        public required string ContentType { get; set; }

        public long ContentId { get; set; }

        /// <summary>The item's title; null once it was deleted (the bookmark stays until the user removes it).</summary>
        public string? Title { get; set; }

        public DateTimeOffset CreationDate { get; set; }
    }
}
