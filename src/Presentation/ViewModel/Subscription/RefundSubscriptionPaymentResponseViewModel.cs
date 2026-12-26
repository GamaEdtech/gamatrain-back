namespace GamaEdtech.Presentation.ViewModel.Subscription
{
    public sealed class RefundSubscriptionPaymentResponseViewModel
    {
        public decimal RefundedAmount { get; set; }

        /// <summary>The subscription is over. False after asking for it means the refund worked but the cancellation didn't.</summary>
        public bool SubscriptionCancelled { get; set; }
    }
}
