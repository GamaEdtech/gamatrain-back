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
    /// A player's practice on one day of their own time zone: time played toward the daily goal, answers, XP. Unique per
    /// user and day. The streak, the week strip, the leaderboard and the admin's daily numbers read it. See
    /// docs/business/practice-game.md.
    /// </summary>
    [Table(nameof(PracticeDay))]
    public class PracticeDay : IEntity<PracticeDay, long>, IUserId<long>, ICreationDate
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

        [Column(nameof(Day), DataType.Date)]
        [Required]
        public DateOnly Day { get; set; }

        [Column(nameof(Seconds), DataType.Int)]
        [Required]
        public int Seconds { get; set; }

        [Column(nameof(Answered), DataType.Int)]
        [Required]
        public int Answered { get; set; }

        [Column(nameof(Correct), DataType.Int)]
        [Required]
        public int Correct { get; set; }

        [Column(nameof(Xp), DataType.Int)]
        [Required]
        public int Xp { get; set; }

        [Column(nameof(GoalMetAt), DataType.DateTimeOffset)]
        public DateTimeOffset? GoalMetAt { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<PracticeDay> builder)
        {
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasIndex(t => new { t.UserId, t.Day }).IsUnique();
            _ = builder.HasIndex(t => t.Day);
        }
    }
}
