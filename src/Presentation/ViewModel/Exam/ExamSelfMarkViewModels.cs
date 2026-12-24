namespace GamaEdtech.Presentation.ViewModel.Exam
{
    using System.ComponentModel.DataAnnotations;

    /// <summary>The student's own marks for their written answers on a result (<c>POST exams/{id}/result/self-mark</c>).</summary>
    public sealed class ExamSelfMarkRequestViewModel
    {
        [Required]
        [MaxLength(200)]
        public IReadOnlyList<ExamSelfMarkQuestionViewModel>? Questions { get; set; }
    }

    /// <summary>One written answer: the ids of the mark points met when the question has mark points (<c>mark_points</c> on the
    /// result), otherwise the marks given, 0 to the question's <c>marks</c>.</summary>
    public sealed class ExamSelfMarkQuestionViewModel
    {
        public long QuestionId { get; set; }

        public int? Awarded { get; set; }

        [MaxLength(50)]
        public IReadOnlyList<int>? Points { get; set; }
    }
}
