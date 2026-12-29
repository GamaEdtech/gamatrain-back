namespace GamaEdtech.Data.Dto.Provider.PaymentGateway
{
    /// <summary>How a closed checkout ended at the gateway, for the purchase funnel.</summary>
    public sealed class CheckoutOutcomeDto
    {
        /// <summary>The customer submitted a card, whether it was accepted or not.</summary>
        public bool TriedCard { get; set; }

        /// <summary>The gateway's own code for why the last try failed; null when nothing failed or the checkout was paid.</summary>
        public string? DeclineCode { get; set; }

        /// <summary>The country of the bank that issued the card (ISO 3166-1 alpha-2).</summary>
        public string? CardCountry { get; set; }
    }
}
