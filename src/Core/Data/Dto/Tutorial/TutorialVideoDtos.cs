namespace GamaEdtech.Data.Dto.Tutorial
{
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;

    public sealed class TutorialVideoListRequestDto
    {
        public TutorialVideoStatus? Status { get; set; }

        public long? TutorialId { get; set; }

        /// <summary>Only videos watchable on YouTube by this privacy (e.g. the Telegram bot asks for <c>Public</c>).</summary>
        public VideoPrivacy? Privacy { get; set; }

        public int Page { get; set; } = 1;

        public int PageSize { get; set; } = 20;
    }

    public sealed class TutorialVideoListDto
    {
        public int Total { get; set; }

        public IReadOnlyList<TutorialVideoDto> Items { get; set; } = [];
    }

    /// <summary>The YouTube fields an admin reviews and can change; a null field keeps what is stored.</summary>
    public sealed class TutorialVideoEditDto
    {
        public string? Title { get; set; }

        public string? Description { get; set; }

        /// <summary>One tag per item; replaces the stored tags when given.</summary>
        public IReadOnlyList<string>? Tags { get; set; }

        public string? CategoryId { get; set; }

        public VideoPrivacy? Privacy { get; set; }

        public bool? MadeForKids { get; set; }

        public string? Language { get; set; }
    }

    public sealed class TutorialVideoCreateDto
    {
        public required long TutorialId { get; set; }

        public required IFormFile File { get; set; }

        /// <summary>The cover (JPEG or PNG, at most 2 MB), set as the YouTube thumbnail when the video is published.</summary>
        public IFormFile? Thumbnail { get; set; }

        public required int DurationSeconds { get; set; }

        /// <summary>The part of a series this video is (null for a single video); see <see cref="TutorialVideoPartDto"/>.</summary>
        public TutorialVideoPartDto? Part { get; set; }

        /// <summary>The bot's YouTube fields; anything missing is filled from the tutorial.</summary>
        public TutorialVideoEditDto Metadata { get; set; } = new();
    }

    /// <summary>A video's place in a series made from one long tutorial.</summary>
    public sealed class TutorialVideoPartDto
    {
        public int Number { get; set; }

        public int Count { get; set; }

        public string? Title { get; set; }

        /// <summary>The heading of the section the part ends with; the page shows the video after it.</summary>
        public string? AfterHeading { get; set; }

        /// <summary>The series' YouTube playlist (all parts), once its first part is published.</summary>
        public string? PlaylistUrl { get; set; }

        /// <summary>Whether this part is in the series playlist.</summary>
        public bool InPlaylist { get; set; }
    }

    public sealed class TutorialVideoDto
    {
        public long Id { get; set; }

        public long TutorialId { get; set; }

        public string? TutorialTitle { get; set; }

        /// <summary>The tutorial's page on the website.</summary>
        public string? TutorialUrl { get; set; }

        public TutorialStatus? TutorialStatus { get; set; }

        public TutorialVideoStatus? Status { get; set; }

        public string? Title { get; set; }

        public string? Description { get; set; }

        public IReadOnlyList<string> Tags { get; set; } = [];

        public string? CategoryId { get; set; }

        public VideoPrivacy? Privacy { get; set; }

        public bool MadeForKids { get; set; }

        public string? Language { get; set; }

        public int DurationSeconds { get; set; }

        /// <summary>Its place in a series; null for a single video.</summary>
        public TutorialVideoPartDto? Part { get; set; }

        public long? FileSize { get; set; }

        public string? ReviewNote { get; set; }

        public string? YouTubeVideoId { get; set; }

        public string? YouTubeUrl { get; set; }

        public string? PublishError { get; set; }

        public string? ThumbnailError { get; set; }

        /// <summary>Whether the video is in its subject's YouTube playlist.</summary>
        public bool InPlaylist { get; set; }

        public string? PlaylistError { get; set; }

        public DateTimeOffset CreationDate { get; set; }

        public DateTimeOffset? ReviewDate { get; set; }

        public DateTimeOffset? PublishDate { get; set; }

        /// <summary>A short signed link to the file for watching it (one video only, while it is still stored).</summary>
        public Uri? PreviewUrl { get; set; }

        /// <summary>A short signed link to the cover (one video only).</summary>
        public Uri? ThumbnailUrl { get; set; }
    }
}
