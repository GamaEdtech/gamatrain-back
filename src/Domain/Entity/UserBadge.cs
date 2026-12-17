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
    /// A badge a user earned, kept once earned (unique per user and badge) so the weekly report can tell which ones came that
    /// week and the site can show the "new badge" moment once (<see cref="SeenAt"/>). The catalog is <c>BadgeRules</c>. See
    /// docs/business/leaderboard.md, "Badges".
    /// </summary>
    [Table(nameof(UserBadge))]
    public class UserBadge : IEntity<UserBadge, long>, IUserId<long>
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

        /// <summary>The badge's code in <c>BadgeRules</c>, e.g. <c>exam-geek-2</c>. Never renamed: earned rows point at it.</summary>
        [Column(nameof(Code), DataType.String)]
        [StringLength(40)]
        [Required]
        public string Code { get; set; } = string.Empty;

        [Column(nameof(EarnedAt), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset EarnedAt { get; set; }

        /// <summary>When the user was shown it; null = still to celebrate.</summary>
        [Column(nameof(SeenAt), DataType.DateTimeOffset)]
        public DateTimeOffset? SeenAt { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<UserBadge> builder)
        {
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasIndex(t => new { t.UserId, t.Code }).IsUnique();
            _ = builder.HasIndex(t => t.EarnedAt);
        }
    }
}
