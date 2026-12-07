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
    /// One round of the practice game: the questions served (only these can be answered in it) and its result. See
    /// docs/business/practice-game.md.
    /// </summary>
    [Table(nameof(PracticeRound))]
    public class PracticeRound : IEntity<PracticeRound, long>, IUserId<long>, ICreationDate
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

        [Column(nameof(BoardId), DataType.Int)]
        public int? BoardId { get; set; }

        [Column(nameof(QualificationId), DataType.Int)]
        public int? QualificationId { get; set; }

        [Column(nameof(SyllabusId), DataType.Int)]
        public int? SyllabusId { get; set; }

        /// <summary>The <c>ExamQuestions</c> ids served, comma separated, in play order.</summary>
        [Column(nameof(QuestionIds), DataType.String)]
        [StringLength(400)]
        [Required]
        public string QuestionIds { get; set; } = string.Empty;

        [Column(nameof(Answered), DataType.Int)]
        [Required]
        public int Answered { get; set; }

        [Column(nameof(Correct), DataType.Int)]
        [Required]
        public int Correct { get; set; }

        [Column(nameof(Xp), DataType.Int)]
        [Required]
        public int Xp { get; set; }

        /// <summary>Right answers in a row, now.</summary>
        [Column(nameof(Combo), DataType.Int)]
        [Required]
        public int Combo { get; set; }

        [Column(nameof(BestCombo), DataType.Int)]
        [Required]
        public int BestCombo { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        [Column(nameof(FinishedAt), DataType.DateTimeOffset)]
        public DateTimeOffset? FinishedAt { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<PracticeRound> builder)
        {
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasIndex(t => new { t.UserId, t.CreationDate });
            _ = builder.HasIndex(t => t.CreationDate);
        }
    }
}
