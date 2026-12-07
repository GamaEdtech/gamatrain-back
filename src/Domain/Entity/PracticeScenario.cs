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
    /// A question of the practice game told as a mission: a short story, a machine to fix and four things to choose from,
    /// one per option. Optional: a question without a confirmed scenario plays as answer blocks. One per question. See
    /// docs/business/practice-game.md, "Scenarios".
    /// </summary>
    [Table(nameof(PracticeScenario))]
    public class PracticeScenario : IEntity<PracticeScenario, long>, ICreationDate
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(QuestionId), DataType.Long)]
        [Required]
        public long QuestionId { get; set; }

        /// <summary>Only <see cref="Status.Confirmed"/> is played. The AI writer saves confirmed (live at once); a reviewer
        /// can reject one, or leave <see cref="Feedback"/> and keep it playing.</summary>
        [Column(nameof(Status), DataType.Byte)]
        [Required]
        public Status Status { get; set; } = Status.Review;

        /// <summary>The mission, one or two sentences that end in the question it asks (plain text).</summary>
        [Column(nameof(Mission), DataType.UnicodeString)]
        [StringLength(400)]
        [Required]
        public string Mission { get; set; } = string.Empty;

        /// <summary>What the robot has to fix or open: one of <c>PracticeRules.ScenarioTargets</c>.</summary>
        [Column(nameof(Target), DataType.String)]
        [StringLength(20)]
        [Required]
        public string Target { get; set; } = string.Empty;

        /// <summary>What the four options become: one of <c>PracticeRules.ScenarioItems</c>.</summary>
        [Column(nameof(Item), DataType.String)]
        [StringLength(20)]
        [Required]
        public string Item { get; set; } = string.Empty;

        /// <summary>Shown when the right one is chosen (plain text).</summary>
        [Column(nameof(Success), DataType.UnicodeString)]
        [StringLength(200)]
        public string? Success { get; set; }

        /// <summary>Who wrote it: a person, or the account the AI writer runs as.</summary>
        [Column(nameof(CreationUserId), DataType.Long)]
        [Required]
        public long CreationUserId { get; set; }
        public ApplicationUser? CreationUser { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        [Column(nameof(ReviewUserId), DataType.Long)]
        public long? ReviewUserId { get; set; }

        [Column(nameof(ReviewDate), DataType.DateTimeOffset)]
        public DateTimeOffset? ReviewDate { get; set; }

        /// <summary>A reviewer's comment asking for a rewrite, without taking the scenario off the game. Cleared when it is
        /// rewritten (saved again).</summary>
        [Column(nameof(Feedback), DataType.UnicodeString)]
        [StringLength(500)]
        public string? Feedback { get; set; }

        /// <summary>Set with <see cref="Feedback"/>: the rewrite queue is read highest first.</summary>
        [Column(nameof(FeedbackPriority), DataType.Byte)]
        public PracticeScenarioPriority? FeedbackPriority { get; set; }

        [Column(nameof(FeedbackUserId), DataType.Long)]
        public long? FeedbackUserId { get; set; }

        [Column(nameof(FeedbackDate), DataType.DateTimeOffset)]
        public DateTimeOffset? FeedbackDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<PracticeScenario> builder)
        {
            _ = builder.HasOne<ExamQuestion>().WithMany().HasForeignKey(t => t.QuestionId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasOne(t => t.CreationUser).WithMany().HasForeignKey(t => t.CreationUserId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasIndex(t => t.QuestionId).IsUnique();
            _ = builder.HasIndex(t => new { t.Status, t.CreationDate });
            _ = builder.HasIndex(t => new { t.FeedbackPriority, t.FeedbackDate }).HasFilter("[Feedback] IS NOT NULL");
            _ = builder.OwnEnumeration<PracticeScenario, Status, byte>(t => t.Status);
            _ = builder.OwnEnumeration<PracticeScenario, PracticeScenarioPriority, byte>(t => t.FeedbackPriority);
        }
    }
}
