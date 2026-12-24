namespace GamaEdtech.Data.Dto.Exam
{
    /// <summary>The marks a student gives their own written answers on a result (<c>POST exams/{id}/result/self-mark</c>).</summary>
    public sealed class ExamSelfMarkRequestDto
    {
        /// <summary>The result (the attempt's id), as <c>GET exams/{id}/result</c> takes it.</summary>
        public required long ResultId { get; set; }

        /// <summary>The caller; only the result's own student can mark it.</summary>
        public required long UserId { get; set; }

        public required IReadOnlyList<QuestionMark> Questions { get; set; }

        /// <summary>One written answer's marks: the mark points ticked when the question has them, otherwise the marks given.</summary>
        public sealed class QuestionMark
        {
            public long QuestionId { get; set; }

            public int? Awarded { get; set; }

            public IReadOnlyList<int>? Points { get; set; }
        }
    }
}
