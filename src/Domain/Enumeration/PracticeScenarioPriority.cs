namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>How soon a reviewer's comment on a practice scenario should be acted on: the rewrite queue is read highest first.
    /// See docs/business/practice-game.md, "Scenarios".</summary>
    public sealed class PracticeScenarioPriority : Enumeration<PracticeScenarioPriority, byte>
    {
        [Display]
        public static readonly PracticeScenarioPriority Low = new(nameof(Low), 1);

        [Display]
        public static readonly PracticeScenarioPriority Normal = new(nameof(Normal), 2);

        /// <summary>Wrong or misleading: rewrite first.</summary>
        [Display]
        public static readonly PracticeScenarioPriority High = new(nameof(High), 3);

        public PracticeScenarioPriority()
        {
        }

        public PracticeScenarioPriority(string name, byte value)
            : base(name, value)
        {
        }
    }
}
