namespace GamaEdtech.Data.Dto.Exam
{
    /// <summary>Whether the caller's written answers can be AI-marked: the feature is on (<c>AiMarking:Enabled</c>), their
    /// subscription has the AiMarking feature, and how many answers it can still mark (<see cref="Left"/>, null when the plan
    /// sets no limit).</summary>
    public sealed class ExamAiMarkingStatusDto
    {
        public bool Enabled { get; set; }

        public bool Available { get; set; }

        public int? Left { get; set; }
    }

    /// <summary>What asking for AI marking of a result did: how many answers were sent to the AI, or that the attempt was already
    /// sent (once per attempt; nothing is charged again).</summary>
    public sealed class ExamAiMarkRequestResultDto
    {
        public int Queued { get; set; }

        public bool AlreadyRequested { get; set; }
    }
}
