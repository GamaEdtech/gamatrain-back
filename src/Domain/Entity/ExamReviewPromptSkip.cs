namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Entity.Identity;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// A participant passed over the "how was this exam?" step shown between finishing an exam and its result (2026-12-13): one
    /// row per user and exam (the unique index), so that exam is not asked about again, and the run of skips since their last
    /// review pauses the step for them. See docs/business/exams-and-content.md, "Review step before the result".
    /// </summary>
    [Table(nameof(ExamReviewPromptSkip))]
    public class ExamReviewPromptSkip : IEntity<ExamReviewPromptSkip, long>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(UserId), DataType.Long)]
        [Required]
        public long UserId { get; set; }
        public ApplicationUser? User { get; set; }

        [Column(nameof(ExamId), DataType.Long)]
        [Required]
        public long ExamId { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<ExamReviewPromptSkip> builder)
        {
            _ = builder.HasIndex(t => new { t.UserId, t.ExamId }).IsUnique();
            _ = builder.HasIndex(t => new { t.UserId, t.CreationDate });
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}
