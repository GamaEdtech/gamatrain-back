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
    /// A user's practice game profile: XP, streak, daily goal, totals for badges, the equipped theme and the reminder
    /// email setting. One row per user, made on their first round. See docs/business/practice-game.md.
    /// </summary>
    [Table(nameof(PracticePlayer))]
    public class PracticePlayer : IEntity<PracticePlayer, long>, IUserId<long>, ICreationDate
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

        [Column(nameof(Xp), DataType.Long)]
        [Required]
        public long Xp { get; set; }

        /// <summary>Days in a row with the daily goal met, as of <see cref="LastGoalDay"/>. Read through
        /// <c>PracticeRules.CurrentStreak</c>: a streak whose last day is too far back reads as 0.</summary>
        [Column(nameof(Streak), DataType.Int)]
        [Required]
        public int Streak { get; set; }

        [Column(nameof(LongestStreak), DataType.Int)]
        [Required]
        public int LongestStreak { get; set; }

        /// <summary>The last day (in the player's time zone) the daily goal was met.</summary>
        [Column(nameof(LastGoalDay), DataType.Date)]
        public DateOnly? LastGoalDay { get; set; }

        /// <summary>Streak freezes held: each covers one missed day. Earned every 7 days of streak, at most 2.</summary>
        [Column(nameof(Freezes), DataType.Byte)]
        [Required]
        public byte Freezes { get; set; }

        /// <summary>The daily goal in minutes of play: 5, 10 or 15.</summary>
        [Column(nameof(GoalMinutes), DataType.Byte)]
        [Required]
        public byte GoalMinutes { get; set; } = 5;

        /// <summary>IANA time zone from the player's browser; days and reminders follow it. Null means UTC.</summary>
        [Column(nameof(TimeZone), DataType.String)]
        [StringLength(64)]
        public string? TimeZone { get; set; }

        /// <summary>The player asked for the daily reminder email. Off until they turn it on.</summary>
        [Column(nameof(Reminders), DataType.Boolean)]
        [Required]
        public bool Reminders { get; set; }

        [Column(nameof(Theme), DataType.String)]
        [StringLength(32)]
        [Required]
        public string Theme { get; set; } = "meadow";

        [Column(nameof(BoardId), DataType.Int)]
        public int? BoardId { get; set; }

        [Column(nameof(QualificationId), DataType.Int)]
        public int? QualificationId { get; set; }

        [Column(nameof(SyllabusId), DataType.Int)]
        public int? SyllabusId { get; set; }

        [Column(nameof(Answered), DataType.Int)]
        [Required]
        public int Answered { get; set; }

        [Column(nameof(Correct), DataType.Int)]
        [Required]
        public int Correct { get; set; }

        [Column(nameof(Rounds), DataType.Int)]
        [Required]
        public int Rounds { get; set; }

        /// <summary>Finished rounds with every answer right.</summary>
        [Column(nameof(PerfectRounds), DataType.Int)]
        [Required]
        public int PerfectRounds { get; set; }

        [Column(nameof(BestCombo), DataType.Int)]
        [Required]
        public int BestCombo { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        [Column(nameof(LastPlayedAt), DataType.DateTimeOffset)]
        public DateTimeOffset? LastPlayedAt { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<PracticePlayer> builder)
        {
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasIndex(t => t.UserId).IsUnique();
            _ = builder.HasIndex(t => new { t.Reminders, t.LastPlayedAt });
        }
    }
}
