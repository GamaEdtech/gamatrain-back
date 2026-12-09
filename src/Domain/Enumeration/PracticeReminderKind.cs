namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>Which practice reminder a player got. See docs/business/practice-game.md, "Reminder email".</summary>
    public sealed class PracticeReminderKind : Enumeration<PracticeReminderKind, byte>
    {
        /// <summary>A live streak that ends at midnight unless today's goal is met.</summary>
        [Display]
        public static readonly PracticeReminderKind StreakAtRisk = new(nameof(StreakAtRisk), 1);

        /// <summary>No streak to lose, but the player was here in the last few days.</summary>
        [Display]
        public static readonly PracticeReminderKind DailyGoal = new(nameof(DailyGoal), 2);

        /// <summary>The last nudge after a week away; nothing more is sent after it until they play again.</summary>
        [Display]
        public static readonly PracticeReminderKind ComeBack = new(nameof(ComeBack), 3);

        public PracticeReminderKind()
        {
        }

        public PracticeReminderKind(string name, byte value)
            : base(name, value)
        {
        }
    }
}
