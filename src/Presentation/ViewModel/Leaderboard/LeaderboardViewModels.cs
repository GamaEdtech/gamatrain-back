namespace GamaEdtech.Presentation.ViewModel.Leaderboard
{
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Domain.Enumeration;

    /// <summary><c>GET leaderboard</c>: the Everyone board. Each value is optional: this week, global, all XP by default.</summary>
    public sealed class LeaderboardRequestViewModel
    {
        /// <summary><c>Week</c> or <c>All</c> (all-time).</summary>
        public LeaderboardPeriod? Period { get; set; }

        /// <summary><c>Global</c>, <c>School</c>, <c>Country</c> or <c>Grade</c>; anything but global needs a signed-in caller.</summary>
        public LeaderboardScope? Scope { get; set; }

        /// <summary><c>All</c> XP or <c>Practice</c> game XP only.</summary>
        public LeaderboardSource? Source { get; set; }
    }

    /// <summary><c>PUT leaderboard/settings</c>.</summary>
    public sealed class LeaderboardSettingsRequestViewModel
    {
        /// <summary>Hide me from every board others see. I keep my XP and still see my own place.</summary>
        [Display]
        [Required]
        public bool? Hidden { get; set; }
    }

    /// <summary><c>PUT admin/leaderboard/accounts/{userId}/excluded</c>.</summary>
    public sealed class LeaderboardExcludeRequestViewModel
    {
        /// <summary>True: not a learner, off every board. False: ranked again.</summary>
        [Display]
        [Required]
        public bool? Excluded { get; set; }
    }
}
