namespace GamaEdtech.Presentation.ViewModel.Tutorial
{
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.Converter;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;

    /// <summary>The video bot's upload (a form): the MP4, its tutorial and duration, and optionally its YouTube fields
    /// (tags one per line or comma separated); anything missing is filled from the tutorial.</summary>
    public sealed class TutorialVideoCreateRequestViewModel
    {
        [Display]
        [Required]
        public long? TutorialId { get; set; }

        [Display]
        [Required]
        public IFormFile? File { get; set; }

        /// <summary>The cover: JPEG or PNG, 1280x720, at most 2 MB (optional).</summary>
        [Display]
        public IFormFile? Thumbnail { get; set; }

        [Display]
        [Required]
        public int? DurationSeconds { get; set; }

        [Display]
        public string? Title { get; set; }

        [Display]
        public string? Description { get; set; }

        [Display]
        public string? Tags { get; set; }

        [Display]
        public string? Language { get; set; }

        /// <summary>For one part of a series (a long tutorial as several short videos): its number, 1 to <see cref="PartCount"/>.
        /// Leave the four part fields out for a single video.</summary>
        [Display]
        public int? PartNumber { get; set; }

        /// <summary>How many parts the series has (2 to 10).</summary>
        [Display]
        public int? PartCount { get; set; }

        /// <summary>The part's own name (at most 100 characters).</summary>
        [Display]
        public string? PartTitle { get; set; }

        /// <summary>The heading of the tutorial's section the part ends with; the page shows the video after that section.</summary>
        [Display]
        public string? AfterHeading { get; set; }
    }

    /// <summary>A video's place in a series made from one long tutorial.</summary>
    public sealed class TutorialVideoPartViewModel
    {
        public int Number { get; set; }

        public int Count { get; set; }

        public string? Title { get; set; }

        public string? AfterHeading { get; set; }

        /// <summary>The series' YouTube playlist (all parts), once its first part is published.</summary>
        public string? PlaylistUrl { get; set; }

        public bool InPlaylist { get; set; }
    }

    /// <summary>The YouTube fields an admin reviews; a field left out keeps its value.</summary>
    public sealed class TutorialVideoEditRequestViewModel
    {
        [Display]
        public string? Title { get; set; }

        [Display]
        public string? Description { get; set; }

        [Display]
        public IReadOnlyList<string>? Tags { get; set; }

        [Display]
        public string? CategoryId { get; set; }

        [Display]
        [JsonConverter(typeof(EnumerationConverter<VideoPrivacy, byte>))]
        public VideoPrivacy? Privacy { get; set; }

        [Display]
        public bool? MadeForKids { get; set; }

        [Display]
        public string? Language { get; set; }
    }

    public sealed class TutorialVideoRejectRequestViewModel
    {
        [Display]
        [StringLength(1000)]
        public string? Note { get; set; }
    }

    public sealed class TutorialVideoListResponseViewModel
    {
        public int Total { get; set; }

        public IReadOnlyList<TutorialVideoResponseViewModel> Items { get; set; } = [];
    }

    public sealed class TutorialVideoResponseViewModel
    {
        public long Id { get; set; }

        public long TutorialId { get; set; }

        public string? TutorialTitle { get; set; }

        public string? TutorialUrl { get; set; }

        [JsonConverter(typeof(EnumerationConverter<TutorialStatus, byte>))]
        public TutorialStatus? TutorialStatus { get; set; }

        [JsonConverter(typeof(EnumerationConverter<TutorialVideoStatus, byte>))]
        public TutorialVideoStatus? Status { get; set; }

        public string? Title { get; set; }

        public string? Description { get; set; }

        public IReadOnlyList<string> Tags { get; set; } = [];

        public string? CategoryId { get; set; }

        [JsonConverter(typeof(EnumerationConverter<VideoPrivacy, byte>))]
        public VideoPrivacy? Privacy { get; set; }

        public bool MadeForKids { get; set; }

        public string? Language { get; set; }

        public int DurationSeconds { get; set; }

        /// <summary>Its place in a series; null for a single video.</summary>
        public TutorialVideoPartViewModel? Part { get; set; }

        public long? FileSize { get; set; }

        public string? ReviewNote { get; set; }

        public string? YouTubeVideoId { get; set; }

        public string? YouTubeUrl { get; set; }

        public string? PublishError { get; set; }

        public string? ThumbnailError { get; set; }

        /// <summary>Whether the video is in its subject's YouTube playlist.</summary>
        public bool InPlaylist { get; set; }

        /// <summary>Why it could not be put in its playlist; the job tries again a day later.</summary>
        public string? PlaylistError { get; set; }

        public DateTimeOffset CreationDate { get; set; }

        public DateTimeOffset? ReviewDate { get; set; }

        public DateTimeOffset? PublishDate { get; set; }

        public Uri? PreviewUrl { get; set; }

        public Uri? ThumbnailUrl { get; set; }
    }

    public sealed class TutorialVideoThumbnailRequestViewModel
    {
        /// <summary>JPEG or PNG, 1280x720, at most 2 MB.</summary>
        [Display]
        [Required]
        public IFormFile? File { get; set; }
    }
}
