namespace GamaEdtech.Data.Dto.Exam
{
    using GamaEdtech.Data.Dto.Subscription;

    /// <summary>Whether the caller's written answers can be AI-marked: the feature is on (<c>AiMarking:Enabled</c>), their
    /// subscription has the AiMarking feature, and how many gems it has left (<see cref="Left"/>, null when the plan
    /// sets no limit).</summary>
    public sealed class ExamAiMarkingStatusDto
    {
        public bool Enabled { get; set; }

        public bool Available { get; set; }

        public int? Left { get; set; }

        /// <summary>Gems one answer costs (<c>AiMarkingGemsPerAnswer</c>); <see cref="Left"/> is in the same gems.</summary>
        public int GemsPerAnswer { get; set; }
    }

    /// <summary>What asking for AI marking of a result did: how many answers were sent to the AI, or that the attempt was already
    /// sent (once per attempt; nothing is charged again).</summary>
    public sealed class ExamAiMarkRequestResultDto
    {
        public int Queued { get; set; }

        public bool AlreadyRequested { get; set; }

        /// <summary>On a noSubscription or noQuota refusal: why, the current plan and the plans that have AI marking with their
        /// prices (the same offer a refused download carries), so the page can open the plans and come back to this result.</summary>
        public ConsumeQuotaResponseDto? Offer { get; set; }
    }
}
