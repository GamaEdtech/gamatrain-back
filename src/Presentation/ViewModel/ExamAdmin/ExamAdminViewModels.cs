namespace GamaEdtech.Presentation.ViewModel.ExamAdmin
{
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>An exam's settings as the admin saves them (gama-api type ids); its questions are set on their own.</summary>
    public sealed class ExamEditRequestViewModel
    {
        [Display]
        [Required]
        [StringLength(500)]
        public string? Title { get; set; }

        [Display]
        public int? BoardId { get; set; }

        [Display]
        public int? GradeId { get; set; }

        [Display]
        public int? SubjectId { get; set; }

        /// <summary>Topic ids joined by "+".</summary>
        [Display]
        [StringLength(200)]
        public string? CoreTopicIds { get; set; }

        [Display]
        public int? ExamTypeId { get; set; }

        [Display]
        public byte? Level { get; set; }

        [Display]
        public int? DurationMinutes { get; set; }

        /// <summary>1 normal, 2 negative marking.</summary>
        [Display]
        public byte? ScoreType { get; set; }

        [Display]
        public int? EduYear { get; set; }

        [Display]
        public byte? EduMonth { get; set; }

        [Display]
        public DateTimeOffset? StartDate { get; set; }

        [Display]
        public DateTimeOffset? EndDate { get; set; }
    }

    /// <summary>gama-api's status code: an exam's 0 waiting, 1 published, 2 rejected, 3 needs changes, 5 cloned, 6 draft, 7
    /// published by its teacher; a question's 0 waiting, 1 confirmed, 2 rejected.</summary>
    public sealed class ExamStatusRequestViewModel
    {
        [Display]
        [Required]
        public byte? Status { get; set; }
    }

    public sealed class ExamQuestionsRequestViewModel
    {
        /// <summary>The exam's questions, in order.</summary>
        [Display]
        [Required]
        public IReadOnlyList<long>? QuestionIds { get; set; }
    }

    /// <summary>A question as the admin saves it: HTML (images through <c>EditorImages</c>), sanitized on save.</summary>
    public sealed class ExamQuestionRequestViewModel
    {
        [Display]
        public int? BoardId { get; set; }

        [Display]
        public int? GradeId { get; set; }

        [Display]
        [Required]
        public int? SubjectId { get; set; }

        [Display]
        [StringLength(100)]
        public string? CoreTopicIds { get; set; }

        [Display]
        public byte? Level { get; set; }

        /// <summary>1 four-choice, 2 descriptive, 4 two-choice, 8 true/false, 16 blank, 32 short answer.</summary>
        [Display]
        [Required]
        public byte? Type { get; set; }

        /// <summary>May be empty when the question is only an image (see <see cref="ImageSlots"/>); the save checks it.</summary>
        [Display]
        public string? Question { get; set; }

        [Display]
        public string? AnswerA { get; set; }

        [Display]
        public string? AnswerB { get; set; }

        [Display]
        public string? AnswerC { get; set; }

        [Display]
        public string? AnswerD { get; set; }

        [Display]
        public string? AnswerFull { get; set; }

        /// <summary>The correct option, 1-4.</summary>
        [Display]
        public byte? TrueAnswer { get; set; }

        [Display]
        [StringLength(200)]
        public string? Resource { get; set; }

        [Display]
        public byte? Status { get; set; }

        /// <summary>The separate image places (<c>question</c>, <c>a</c>-<c>d</c>) that will hold an image once this save and the
        /// form's queued uploads are done, so an option (or the question) that is only an image counts as given. Omitted: the
        /// question's stored images count.</summary>
        [Display]
        public IReadOnlyList<string>? ImageSlots { get; set; }

        /// <summary>The printed marks (1-100). Send <see cref="Marks"/>, <see cref="MarkPoints"/> and <see cref="NotMarkedOnline"/>
        /// together; all three left out keep the question's own.</summary>
        [Display]
        [Range(1, 100)]
        public byte? Marks { get; set; }

        /// <summary>A written question's mark points from the mark scheme (HTML), in order, at most 20.</summary>
        [Display]
        [System.ComponentModel.DataAnnotations.MaxLength(20)]
        public IReadOnlyList<ExamMarkPointViewModel>? MarkPoints { get; set; }

        /// <summary>A written question answered by drawing or plotting: not marked online.</summary>
        [Display]
        public bool? NotMarkedOnline { get; set; }
    }

    /// <summary>One mark point of a written question's mark scheme.</summary>
    public sealed class ExamMarkPointViewModel
    {
        [Required]
        [StringLength(2000)]
        public string? Text { get; set; }

        [Range(1, 20)]
        public int Marks { get; set; }
    }
}
