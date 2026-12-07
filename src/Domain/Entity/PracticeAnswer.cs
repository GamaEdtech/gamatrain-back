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
    /// One answer in a practice round, checked on the server. Unique per round and question, so a question is scored once
    /// per round. Also what review picks (questions answered wrong) and the admin's hardest questions come from. See
    /// docs/business/practice-game.md.
    /// </summary>
    [Table(nameof(PracticeAnswer))]
    public class PracticeAnswer : IEntity<PracticeAnswer, long>, IUserId<long>, ICreationDate
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(RoundId), DataType.Long)]
        [Required]
        public long RoundId { get; set; }
        public PracticeRound? Round { get; set; }

        [Column(nameof(UserId), DataType.Long)]
        [Required]
        public long UserId { get; set; }

        /// <summary>The <c>ExamQuestions</c> id (no foreign key, like other references to the copied question bank).</summary>
        [Column(nameof(QuestionId), DataType.Long)]
        [Required]
        public long QuestionId { get; set; }

        [Column(nameof(SyllabusId), DataType.Int)]
        public int? SyllabusId { get; set; }

        /// <summary>The option picked, 1 to 4.</summary>
        [Column(nameof(Choice), DataType.Byte)]
        [Required]
        public byte Choice { get; set; }

        [Column(nameof(IsCorrect), DataType.Boolean)]
        [Required]
        public bool IsCorrect { get; set; }

        /// <summary>Thinking time the client reported, capped (<c>PracticeRules.MaxAnswerSeconds</c>).</summary>
        [Column(nameof(Seconds), DataType.Int)]
        [Required]
        public int Seconds { get; set; }

        [Column(nameof(Xp), DataType.Int)]
        [Required]
        public int Xp { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<PracticeAnswer> builder)
        {
            _ = builder.HasOne(t => t.Round).WithMany().HasForeignKey(t => t.RoundId).OnDelete(DeleteBehavior.Cascade);
            _ = builder.HasIndex(t => new { t.RoundId, t.QuestionId }).IsUnique();
            _ = builder.HasIndex(t => new { t.UserId, t.QuestionId });
            _ = builder.HasIndex(t => new { t.QuestionId, t.IsCorrect });
            _ = builder.HasIndex(t => t.CreationDate);
        }
    }
}
