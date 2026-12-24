namespace GamaEdtech.Presentation.ViewModel.Exam
{
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.Converter;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.Game;

    /// <summary><c>GET exams/ai-marking</c>: whether the caller's written answers can be AI-marked.</summary>
    public sealed class ExamAiMarkingStatusViewModel
    {
        /// <summary>AI marking is switched on for the site.</summary>
        public bool Enabled { get; set; }

        /// <summary>The caller's plan has AI marking with gems left for at least one answer.</summary>
        public bool Available { get; set; }

        /// <summary>Gems left in the plan's AiMarking quota (shared with downloads when the plan pools them); null when the plan
        /// sets no limit.</summary>
        public int? Left { get; set; }

        /// <summary>Gems one written answer costs to AI-mark.</summary>
        public int GemsPerAnswer { get; set; }
    }

    /// <summary><c>POST exams/{id}/result/ai-mark</c>: what asking for AI marking did.</summary>
    public sealed class ExamAiMarkResponseViewModel
    {
        /// <summary>Answers sent to the AI; the result shows them as marking until the job ends.</summary>
        public int Queued { get; set; }

        /// <summary>The result was already sent once; nothing was charged again.</summary>
        public bool AlreadyRequested { get; set; }

        /// <summary>On a noSubscription or noQuota refusal, why (the same reasons as a refused download); null otherwise.</summary>
        [JsonConverter(typeof(EnumerationConverter<QuotaFailureReason, byte>))]
        public QuotaFailureReason? Reason { get; set; }

        /// <summary>The caller's active subscription, if any: with one, an upgrade is a plan switch, not a new purchase.</summary>
        public long? CurrentSubscriptionId { get; set; }

        public long? CurrentPlanId { get; set; }

        public string? CurrentPlanTitle { get; set; }

        /// <summary>The plans that have AI marking, with their prices (as on a refused download).</summary>
        public IEnumerable<UpgradeSuggestionViewModel>? UpgradeSuggestions { get; set; }

        public IEnumerable<string>? AvailableBillingIntervals { get; set; }
    }
}
