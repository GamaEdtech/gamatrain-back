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
    /// The section of the YouTube channel page for one level (curriculum qualification), titled with the level's name and
    /// holding its public subject playlists (<see cref="TutorialVideoPlaylist"/>). A channel has at most 12 sections.
    /// </summary>
    [Table(nameof(TutorialVideoChannelSection))]
    public class TutorialVideoChannelSection : IEntity<TutorialVideoChannelSection, int>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Int)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public int Id { get; set; }

        [Column(nameof(CurriculumQualificationId), DataType.Int)]
        [Required]
        public int CurriculumQualificationId { get; set; }

        /// <summary>Null until YouTube has made the section.</summary>
        [Column(nameof(YouTubeSectionId), DataType.String)]
        [StringLength(64)]
        public string? YouTubeSectionId { get; set; }

        /// <summary>Why YouTube refused the last change of the section; the playlists stay as they are.</summary>
        [Column(nameof(Error), DataType.UnicodeString)]
        [StringLength(1000)]
        public string? Error { get; set; }

        [Column(nameof(LastSyncDate), DataType.DateTimeOffset)]
        public DateTimeOffset? LastSyncDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<TutorialVideoChannelSection> builder)
        {
            _ = builder.HasIndex(t => t.CurriculumQualificationId).IsUnique();
            _ = builder.HasOne<Curriculum.CurriculumQualification>().WithMany().HasForeignKey(t => t.CurriculumQualificationId).OnDelete(DeleteBehavior.NoAction);
        }
    }
}
