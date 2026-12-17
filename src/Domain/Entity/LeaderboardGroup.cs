namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;

    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// A weekly group of up to 30 students who race each other that week. A student joins one with their first XP of the
    /// week: an open group of the nearest activity band (<see cref="Band"/>, from last week's XP), else a new one. See
    /// docs/business/leaderboard.md.
    /// </summary>
    [Table(nameof(LeaderboardGroup))]
    public class LeaderboardGroup : IEntity<LeaderboardGroup, long>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(WeekStart), DataType.Date)]
        [Required]
        public DateOnly WeekStart { get; set; }

        /// <summary>The activity band of the member who opened it (0 = new or quiet ... 4 = very active).</summary>
        [Column(nameof(Band), DataType.Byte)]
        [Required]
        public byte Band { get; set; }

        /// <summary>Members so far. Only ever raised, by an update guarded on the cap, so two joins can't both take the last seat.</summary>
        [Column(nameof(Members), DataType.Int)]
        [Required]
        public int Members { get; set; }

        /// <summary>Set when the week's places and badges were given out.</summary>
        [Column(nameof(ClosedAt), DataType.DateTimeOffset)]
        public DateTimeOffset? ClosedAt { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<LeaderboardGroup> builder) => _ = builder.HasIndex(t => new { t.WeekStart, t.Members });
    }
}
