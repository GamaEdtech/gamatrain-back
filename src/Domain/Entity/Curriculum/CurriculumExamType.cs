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
    /// What kind of exam an exam is (Paper 1, Topical, Multiple Choice, Olympiad...): gama-api's <c>exam_type</c> list (lookup
    /// list 22), the one lookup list the curriculum copy never brought over. An exam stores the old id
    /// (<c>Exams.CoreExamTypeId</c>), so a row keeps it in <see cref="LegacyId"/>. Filled on 2026-12-01 from the lookup list
    /// (migration <c>AddCurriculumExamTypes</c>). See docs/business/curriculum.md.
    /// </summary>
    [Table(nameof(CurriculumExamType))]
    public class CurriculumExamType : IEntity<CurriculumExamType, int>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Int)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public int Id { get; set; }

        /// <summary>The lookup item's id, which exams store; null for one added here.</summary>
        [Column(nameof(LegacyId), DataType.Int)]
        public int? LegacyId { get; set; }

        [Column(nameof(Name), DataType.UnicodeString)]
        [StringLength(200)]
        [Required]
        public string? Name { get; set; }

        [Column(nameof(ListOrder), DataType.Int)]
        [Required]
        public int ListOrder { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<CurriculumExamType> builder) =>
            _ = builder.HasIndex(t => t.LegacyId).IsUnique(true).HasFilter("[LegacyId] IS NOT NULL");
    }
}
