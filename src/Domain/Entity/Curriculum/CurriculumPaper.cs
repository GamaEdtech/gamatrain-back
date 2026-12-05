namespace GamaEdtech.Domain.Entity.Curriculum
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// A component of a syllabus that is sat on its own: "Paper 4" (short label "4"), IB "Paper 1" at HL, NECTA "031/2".
    /// </summary>
    [Table(nameof(CurriculumPaper))]
    public class CurriculumPaper : IEntity<CurriculumPaper, int>, IContentLocalizeable
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Int)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public int Id { get; set; }

        /// <summary>Its old id (a paper type): one is shared by the board's paper types of the same name, so several papers can carry the same one; a new name gets a fresh one from the <c>CurriculumLegacyIds</c> sequence.</summary>
        [Column(nameof(LegacyId), DataType.Int)]
        public int? LegacyId { get; set; }

        [Column(nameof(SyllabusId), DataType.Int)]
        [Required]
        public int SyllabusId { get; set; }

        [Column(nameof(Name), DataType.UnicodeString)]
        [StringLength(100)]
        [Required]
        public string? Name { get; set; }

        /// <summary>What the chip shows ("4") and what <c>{paper}</c> is in a code.</summary>
        [Column(nameof(ShortLabel), DataType.UnicodeString)]
        [StringLength(20)]
        [Required]
        public string? ShortLabel { get; set; }

        /// <summary>Core / Extended, SL / HL, Foundation / Higher, when the board has tiers.</summary>
        [Column(nameof(Tier), DataType.UnicodeString)]
        [StringLength(50)]
        public string? Tier { get; set; }

        [Column(nameof(ListOrder), DataType.Int)]
        [Required]
        public int ListOrder { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<CurriculumPaper> builder)
        {
            _ = builder.HasIndex(t => new { t.SyllabusId, t.ListOrder });
            _ = builder.HasIndex(t => t.LegacyId);
            _ = builder.HasOne<CurriculumSyllabus>().WithMany().HasForeignKey(t => t.SyllabusId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}
