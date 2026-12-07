namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// One practice reminder email per user and day (their time zone). Written before the email goes out; the unique
    /// (UserId, Day) index stops a rerun sending twice. See docs/business/practice-game.md, "Reminder email".
    /// </summary>
    [Table(nameof(PracticeReminderLog))]
    public class PracticeReminderLog : IEntity<PracticeReminderLog, long>, IUserId<long>, ICreationDate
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

        [Column(nameof(Kind), DataType.Byte)]
        [Required]
        public PracticeReminderKind Kind { get; set; } = PracticeReminderKind.StreakAtRisk;

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        /// <summary>When the email was handed to the provider; null while sending.</summary>
        [Column(nameof(SentDate), DataType.DateTimeOffset)]
        public DateTimeOffset? SentDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<PracticeReminderLog> builder)
        {
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasIndex(t => new { t.UserId, t.Day }).IsUnique();
            _ = builder.HasIndex(t => t.Day);
            _ = builder.OwnEnumeration<PracticeReminderLog, PracticeReminderKind, byte>(t => t.Kind);
        }
    }
}
