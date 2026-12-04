namespace GamaEdtech.Domain.Entity.Curriculum
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// A slug a board, qualification (level) or syllabus (subject) had before (since 2026-12-04), so a URL made with it still
    /// finds it: the website redirects (301) such a URL to the one with the current slug, keeping links and search rankings.
    /// Written by the save hook whenever a slug changes, from wherever (the admin, a bot); a slug changed back to one it had
    /// is taken out again. A current slug always wins over another one's earlier slug. See docs/business/curriculum.md, "Slugs".
    /// </summary>
    [Table(nameof(CurriculumSlugHistory))]
    public class CurriculumSlugHistory : IEntity<CurriculumSlugHistory, int>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Int)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public int Id { get; set; }

        [Column(nameof(Kind), DataType.Byte)]
        [Required]
        public CurriculumSlugKind Kind { get; set; } = CurriculumSlugKind.Board;

        /// <summary>The board's, qualification's or syllabus's id.</summary>
        [Column(nameof(EntityId), DataType.Int)]
        [Required]
        public int EntityId { get; set; }

        [Column(nameof(Slug), DataType.String)]
        [StringLength(100)]
        [Required]
        public string? Slug { get; set; }

        /// <summary>When it stopped being the slug.</summary>
        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<CurriculumSlugHistory> builder)
        {
            _ = builder.OwnEnumeration<CurriculumSlugHistory, CurriculumSlugKind, byte>(t => t.Kind);
            _ = builder.HasIndex(t => new { t.Kind, t.EntityId, t.Slug }).IsUnique(true);
            _ = builder.HasIndex(t => new { t.Kind, t.Slug });
        }
    }
}
