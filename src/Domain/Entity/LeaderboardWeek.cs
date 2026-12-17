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
    /// A user's XP in one week (Monday 00:00 UTC), with the part that came from the practice game, and the weekly group they
    /// race in. One row per user and week, made by the first XP of the week. When the week ends, <c>FinalRank</c> and
    /// <c>TopZone</c> record where they finished in their group. See docs/business/leaderboard.md.
    /// </summary>
    [Table(nameof(LeaderboardWeek))]
    public class LeaderboardWeek : IEntity<LeaderboardWeek, long>, IUserId<long>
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

        /// <summary>The Monday (UTC) the week starts on.</summary>
        [Column(nameof(WeekStart), DataType.Date)]
        [Required]
        public DateOnly WeekStart { get; set; }

        /// <summary>All XP earned this week; never below 0 (a reversed contribution can take some back).</summary>
        [Column(nameof(Xp), DataType.Int)]
        [Required]
        public int Xp { get; set; }

        /// <summary>The part of <see cref="Xp"/> from the practice game, for the "Practice" filter.</summary>
        [Column(nameof(PracticeXp), DataType.Int)]
        [Required]
        public int PracticeXp { get; set; }

        /// <summary>When the last XP came: of two users with the same XP, the one who got there first ranks higher.</summary>
        [Column(nameof(LastXpAt), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset LastXpAt { get; set; }

        [Column(nameof(GroupId), DataType.Long)]
        public long? GroupId { get; set; }
        public LeaderboardGroup? Group { get; set; }

        /// <summary>Place in the group when the week closed; null before that, or when the user was in no group.</summary>
        [Column(nameof(FinalRank), DataType.Int)]
        public int? FinalRank { get; set; }

        /// <summary>Finished in the group's badge zone (the top 5, fewer in a small group).</summary>
        [Column(nameof(TopZone), DataType.Boolean)]
        [Required]
        public bool TopZone { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<LeaderboardWeek> builder)
        {
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasOne(t => t.Group).WithMany().HasForeignKey(t => t.GroupId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasIndex(t => new { t.UserId, t.WeekStart }).IsUnique();
            _ = builder.HasIndex(t => new { t.WeekStart, t.Xp });
            _ = builder.HasIndex(t => new { t.GroupId, t.Xp });
        }
    }
}
