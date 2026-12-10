namespace GamaEdtech.Data.Dto.Subscription
{
    public sealed class ConfirmGooglePlayPurchaseRequestDto
    {
        public required long UserId { get; set; }

        /// <summary>The Play subscription (product) id the app bought.</summary>
        public required string ProductId { get; set; }

        /// <summary>The purchase token Google Play gave the app. Checked with Google; nothing else from the client is trusted.</summary>
        public required string PurchaseToken { get; set; }
    }
}
