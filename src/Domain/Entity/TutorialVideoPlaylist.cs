namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// The YouTube playlist of one subject (curriculum syllabus): its published tutorial videos, titled
    /// "{level} · {subject}". Private until it holds <c>TutorialVideoService.PlaylistPublicAt</c> videos, then public and
    /// shown in its level's channel section (<see cref="TutorialVideoChannelSection"/>). See docs/business/tutorials.md, "Videos".
    /// </summary>
    [Table(nameof(TutorialVideoPlaylist))]
    public class TutorialVideoPlaylist : IEntity<TutorialVideoPlaylist, int>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Int)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public int Id { get; set; }

        /// <summary>The subject; one playlist per subject.</summary>
        [Column(nameof(CurriculumSyllabusId), DataType.Int)]
        [Required]
        public int CurriculumSyllabusId { get; set; }

        /// <summary>The subject's level, whose channel section shows the playlist once it is public.</summary>
        [Column(nameof(CurriculumQualificationId), DataType.Int)]
        [Required]
        public int CurriculumQualificationId { get; set; }

        [Column(nameof(YouTubePlaylistId), DataType.String)]
        [StringLength(64)]
        [Required]
        public string? YouTubePlaylistId { get; set; }

        /// <summary>How many videos were added to it.</summary>
        [Column(nameof(VideoCount), DataType.Int)]
        [Required]
        public int VideoCount { get; set; }

        [Column(nameof(IsPublic), DataType.Boolean)]
        [Required]
        public bool IsPublic { get; set; }

        /// <summary>When the job last tried to make it public; a refusal is tried again a day later.</summary>
        [Column(nameof(PublishAttemptDate), DataType.DateTimeOffset)]
        public DateTimeOffset? PublishAttemptDate { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<TutorialVideoPlaylist> builder)
        {
            _ = builder.HasIndex(t => t.CurriculumSyllabusId).IsUnique();
            _ = builder.HasIndex(t => t.CurriculumQualificationId);
            _ = builder.HasOne<Curriculum.CurriculumSyllabus>().WithMany().HasForeignKey(t => t.CurriculumSyllabusId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasOne<Curriculum.CurriculumQualification>().WithMany().HasForeignKey(t => t.CurriculumQualificationId).OnDelete(DeleteBehavior.NoAction);
        }
    }
}
