namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    public sealed class PaymentGateway : Enumeration<PaymentGateway, byte>
    {
        [Display]
        public static readonly PaymentGateway GamaTrain = new(nameof(GamaTrain), 0);

        [Display]
        public static readonly PaymentGateway Stripe = new(nameof(Stripe), 1);

        /// <summary>
        /// Google Play Billing, used only inside the Android app. The purchase happens in the app; the backend only checks its
        /// token with Google and grants the plan (<c>POST subscriptions/google-play</c>), so it never starts a checkout.
        /// </summary>
        [Display]
        public static readonly PaymentGateway GooglePlay = new(nameof(GooglePlay), 2);

        public PaymentGateway()
        {
        }

        public PaymentGateway(string name, byte value) : base(name, value)
        {
        }
    }
}
