namespace GamaEdtech.Data.Dto.Provider.PaymentGateway
{
    /// <summary>A refund the gateway accepted. The customer's bank may still take days to show it.</summary>
    public sealed class RefundPaymentResultDto
    {
        public required string RefundTransactionId { get; set; }

        /// <summary>The payment's total given back, including a part refunded earlier outside this app.</summary>
        public required decimal Amount { get; set; }
    }
}
