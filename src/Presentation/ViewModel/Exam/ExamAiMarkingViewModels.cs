namespace GamaEdtech.Presentation.ViewModel.Exam
{
    /// <summary><c>GET exams/ai-marking</c>: whether the caller's written answers can be AI-marked.</summary>
    public sealed class ExamAiMarkingStatusViewModel
    {
        /// <summary>AI marking is switched on for the site.</summary>
        public bool Enabled { get; set; }

        /// <summary>The caller's subscription has AI marking with some left.</summary>
        public bool Available { get; set; }

        /// <summary>Answers it can still mark; null when the plan sets no limit.</summary>
        public int? Left { get; set; }
    }

    /// <summary><c>POST exams/{id}/result/ai-mark</c>: what asking for AI marking did.</summary>
    public sealed class ExamAiMarkResponseViewModel
    {
        /// <summary>Answers sent to the AI; the result shows them as marking until the job ends.</summary>
        public int Queued { get; set; }

        /// <summary>The result was already sent once; nothing was charged again.</summary>
        public bool AlreadyRequested { get; set; }
    }
}
