namespace GamaEdtech.Presentation.ViewModel.Practice
{
    using GamaEdtech.Common.DataAnnotation;

    /// <summary><c>POST practice/rounds</c>: what to play, always on the GAMA board. A subject wins over a grade; none plays
    /// the whole board.</summary>
    public sealed class PracticeRoundRequestViewModel
    {
        public int? QualificationId { get; set; }

        public int? SyllabusId { get; set; }

        /// <summary>The browser's IANA time zone (e.g. <c>Asia/Tehran</c>): the player's days follow it.</summary>
        [StringLength(64)]
        public string? TimeZone { get; set; }
    }

    /// <summary><c>POST practice/rounds/{id}/answers</c>.</summary>
    public sealed class PracticeAnswerRequestViewModel
    {
        [Display]
        [Required]
        public long? QuestionId { get; set; }

        /// <summary>The option picked, 1 to 4.</summary>
        [Display]
        [Required]
        public int? Choice { get; set; }

        /// <summary>Seconds the player took; capped on the server.</summary>
        public int? Seconds { get; set; }
    }

    /// <summary><c>PUT practice/settings</c>: only the values sent change.</summary>
    public sealed class PracticeSettingsRequestViewModel
    {
        /// <summary>The daily reminder email.</summary>
        public bool? Reminders { get; set; }

        /// <summary>The daily goal in minutes: 5, 10 or 15.</summary>
        public int? GoalMinutes { get; set; }

        [StringLength(64)]
        public string? TimeZone { get; set; }
    }

    /// <summary><c>PUT admin/practicescenarios/{questionId}</c>: a question's mission. Plain text; target and item from the
    /// game's lists.</summary>
    public sealed class PracticeScenarioSaveViewModel
    {
        [Required]
        [StringLength(400)]
        public string? Mission { get; set; }

        [Required]
        [StringLength(20)]
        public string? Target { get; set; }

        [Required]
        [StringLength(20)]
        public string? Item { get; set; }

        [StringLength(200)]
        public string? Success { get; set; }

        /// <summary>Save it confirmed (played at once, the default); false leaves it for review.</summary>
        public bool Confirm { get; set; } = true;
    }

    /// <summary><c>PATCH admin/practicescenarios/{questionId}/feedback</c>: a rewrite comment that keeps the scenario playing.
    /// An empty comment clears it.</summary>
    public sealed class PracticeScenarioFeedbackViewModel
    {
        [StringLength(500)]
        public string? Comment { get; set; }

        /// <summary>Low, Normal or High (name or value); Normal when left out.</summary>
        public string? Priority { get; set; }
    }
}
