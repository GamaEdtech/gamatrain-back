namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>What a bookmark saves (<c>Bookmarks.ContentType</c>, 2026-12-05). Stored: never renumber.</summary>
    public sealed class BookmarkContentType : Enumeration<BookmarkContentType, byte>
    {
        /// <summary>A past paper (or study material).</summary>
        [Display]
        public static readonly BookmarkContentType Paper = new(nameof(Paper), 1);

        [Display]
        public static readonly BookmarkContentType Exam = new(nameof(Exam), 2);

        public BookmarkContentType()
        {
        }

        public BookmarkContentType(string name, byte value)
            : base(name, value)
        {
        }

        /// <summary>Our name or number, or the website's route names (<c>papers</c>, <c>exams</c>); null for anything else.</summary>
        public static BookmarkContentType? FromRouteName(string? name) => name?.Trim().ToUpperInvariant() switch
        {
            null or "" => null,
            "PAPER" or "PAPERS" or "TEST" => Paper,
            "EXAM" or "EXAMS" => Exam,
            _ => name.TryGetFromNameOrValue<BookmarkContentType, byte>(out var parsed) ? parsed : null,
        };
    }
}
