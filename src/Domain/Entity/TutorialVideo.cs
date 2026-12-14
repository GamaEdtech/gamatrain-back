namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// A video made for a tutorial: uploaded by the video bot into private storage, reviewed by an admin with its YouTube
    /// title, description and tags, then uploaded to YouTube by the <c>PublishTutorialVideos</c> job and shown on the
    /// tutorial's page. See docs/business/tutorials.md, "Videos".
    /// </summary>
    [Table(nameof(TutorialVideo))]
    public class TutorialVideo : IEntity<TutorialVideo, long>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(TutorialId), DataType.Long)]
        [Required]
        public long TutorialId { get; set; }
        public Tutorial? Tutorial { get; set; }

        /// <summary>The file in the private <c>TutorialVideo</c> container; removed (null) once the video is on YouTube.</summary>
        [Column(nameof(FileId), DataType.String)]
        [StringLength(200)]
        public string? FileId { get; set; }

        /// <summary>The cover image (JPEG/PNG, at most 2 MB) in the same private container, set as the video's YouTube
        /// thumbnail when it is published; kept afterwards so the admin page can show it.</summary>
        [Column(nameof(ThumbnailFileId), DataType.String)]
        [StringLength(200)]
        public string? ThumbnailFileId { get; set; }

        /// <summary>Why YouTube did not take the cover (for example a channel that is not verified); the video stays published.</summary>
        [Column(nameof(ThumbnailError), DataType.UnicodeString)]
        [StringLength(1000)]
        public string? ThumbnailError { get; set; }

        [Column(nameof(FileSize), DataType.Long)]
        public long? FileSize { get; set; }

        [Column(nameof(DurationSeconds), DataType.Int)]
        [Required]
        public int DurationSeconds { get; set; }

        [Column(nameof(Status), DataType.Byte)]
        [Required]
        public TutorialVideoStatus Status { get; set; } = TutorialVideoStatus.Pending;

        /// <summary>YouTube's title (at most 100 characters, no angle brackets).</summary>
        [Column(nameof(Title), DataType.UnicodeString)]
        [StringLength(100)]
        [Required]
        public string? Title { get; set; }

        /// <summary>YouTube's description (at most 5000 characters, no angle brackets; checked in code). Stored as
        /// <c>nvarchar(max)</c>: SQL Server's sized <c>nvarchar</c> stops at 4000.</summary>
        [Column(nameof(Description), DataType.UnicodeMaxString)]
        public string? Description { get; set; }

        /// <summary>YouTube's tags, one per line (at most 500 characters together).</summary>
        [Column(nameof(Tags), DataType.UnicodeString)]
        [StringLength(1000)]
        public string? Tags { get; set; }

        /// <summary>YouTube's category id; 27 is Education.</summary>
        [Column(nameof(CategoryId), DataType.String)]
        [StringLength(10)]
        [Required]
        public string? CategoryId { get; set; }

        [Column(nameof(Privacy), DataType.Byte)]
        [Required]
        public VideoPrivacy Privacy { get; set; } = VideoPrivacy.Public;

        [Column(nameof(MadeForKids), DataType.Boolean)]
        [Required]
        public bool MadeForKids { get; set; }

        /// <summary>The video's language (BCP-47, e.g. <c>en</c>).</summary>
        [Column(nameof(Language), DataType.String)]
        [StringLength(10)]
        [Required]
        public string? Language { get; set; }

        /// <summary>The admin's reason for a rejection, for the bot or the next version.</summary>
        [Column(nameof(ReviewNote), DataType.UnicodeString)]
        [StringLength(1000)]
        public string? ReviewNote { get; set; }

        [Column(nameof(YouTubeVideoId), DataType.String)]
        [StringLength(20)]
        public string? YouTubeVideoId { get; set; }

        /// <summary>Why the last upload or YouTube update failed, as the provider said.</summary>
        [Column(nameof(PublishError), DataType.UnicodeString)]
        [StringLength(1000)]
        public string? PublishError { get; set; }

        /// <summary>Its entry in its subject's YouTube playlist (<see cref="TutorialVideoPlaylist"/>); null until it was added.</summary>
        [Column(nameof(YouTubePlaylistItemId), DataType.String)]
        [StringLength(100)]
        public string? YouTubePlaylistItemId { get; set; }

        /// <summary>Why the video could not be put in its playlist; the job tries again a day after <see cref="PlaylistAttemptDate"/>.</summary>
        [Column(nameof(PlaylistError), DataType.UnicodeString)]
        [StringLength(1000)]
        public string? PlaylistError { get; set; }

        [Column(nameof(PlaylistAttemptDate), DataType.DateTimeOffset)]
        public DateTimeOffset? PlaylistAttemptDate { get; set; }

        [Column(nameof(CreationUserId), DataType.Long)]
        [Required]
        public long CreationUserId { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        [Column(nameof(ReviewUserId), DataType.Long)]
        public long? ReviewUserId { get; set; }

        [Column(nameof(ReviewDate), DataType.DateTimeOffset)]
        public DateTimeOffset? ReviewDate { get; set; }

        /// <summary>When the upload job claimed it (an upload that never finished stays <c>Uploading</c> from then).</summary>
        [Column(nameof(UploadStartDate), DataType.DateTimeOffset)]
        public DateTimeOffset? UploadStartDate { get; set; }

        /// <summary>When it went up on YouTube: the structured data's upload date.</summary>
        [Column(nameof(PublishDate), DataType.DateTimeOffset)]
        public DateTimeOffset? PublishDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<TutorialVideo> builder)
        {
            _ = builder.HasOne(t => t.Tutorial).WithMany().HasForeignKey(t => t.TutorialId).OnDelete(DeleteBehavior.Cascade);
            _ = builder.OwnEnumeration<TutorialVideo, TutorialVideoStatus, byte>(t => t.Status);
            _ = builder.OwnEnumeration<TutorialVideo, VideoPrivacy, byte>(t => t.Privacy);

            // The upload job claims a video by moving it from Approved to Uploading; a second run that loaded the same row
            // fails its save instead of uploading it twice.
            _ = builder.Property(t => t.Status).IsConcurrencyToken();
            _ = builder.HasIndex(t => new { t.TutorialId, t.Status });
            _ = builder.HasIndex(t => new { t.Status, t.CreationDate });
        }
    }
}
