namespace GamaEdtech.Test.Infrastructure
{
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Infrastructure.Provider.PaymentGateway;

    using Google.Apis.AndroidPublisher.v3.Data;

    using Xunit;

    /// <summary>How Google Play's answer is read: what counts as paid, and which order is a renewal.</summary>
    public class GooglePlaySubscriptionMappingTests
    {
        [Fact]
        public void AnActivePurchaseIsReadInFull()
        {
            var expiry = new DateTimeOffset(2027, 1, 10, 0, 0, 0, TimeSpan.Zero);

            var data = GooglePlaySubscriptionMapping.Map(Purchase("SUBSCRIPTION_STATE_ACTIVE", "GPA.1-2-3-4", expiry));

            Assert.NotNull(data);
            Assert.Equal(StoreSubscriptionState.Active, data.State);
            Assert.Equal("gamatrain_pro", data.ProductId);
            Assert.Equal("monthly", data.BasePlanId);
            Assert.Equal(expiry, data.ExpiryTime);
            Assert.Equal("GPA.1-2-3-4", data.LatestOrderId);
            Assert.True(data.Acknowledged);
            Assert.True(data.AutoRenewing);
            Assert.False(data.TestPurchase);
        }

        [Fact]
        public void APurchaseWithoutALineItemIsNotRead() =>
            Assert.Null(GooglePlaySubscriptionMapping.Map(new SubscriptionPurchaseV2 { SubscriptionState = "SUBSCRIPTION_STATE_ACTIVE" }));

        [Theory]
        [InlineData("SUBSCRIPTION_STATE_ACTIVE", true, true)]
        [InlineData("SUBSCRIPTION_STATE_CANCELED", true, true)]
        [InlineData("SUBSCRIPTION_STATE_IN_GRACE_PERIOD", true, false)]
        [InlineData("SUBSCRIPTION_STATE_ON_HOLD", false, false)]
        [InlineData("SUBSCRIPTION_STATE_EXPIRED", false, false)]
        [InlineData("SUBSCRIPTION_STATE_PENDING", false, false)]
        public void OnlyAPaidPeriodRenews(string state, bool active, bool paid)
        {
            var status = GooglePlaySubscriptionMapping.ToStatus(GooglePlaySubscriptionMapping.Map(Purchase(state, "GPA.1-2-3-4..2", DateTimeOffset.UtcNow.AddDays(30)))!);

            Assert.Equal(active, status.IsActive);
            Assert.Equal(paid, status.LatestInvoiceIsPaid);
        }

        [Theory]
        [InlineData("GPA.1-2-3-4", false)]
        [InlineData("GPA.1-2-3-4..0", true)]
        [InlineData("GPA.1-2-3-4..12", true)]
        public void ARenewalOrderCarriesItsNumber(string orderId, bool renewal)
        {
            var status = GooglePlaySubscriptionMapping.ToStatus(GooglePlaySubscriptionMapping.Map(Purchase("SUBSCRIPTION_STATE_ACTIVE", orderId, DateTimeOffset.UtcNow.AddDays(30)))!);

            Assert.Equal(renewal, status.LatestInvoiceIsRenewal);
            Assert.Equal(orderId, status.LatestInvoiceId);
        }

        [Fact]
        public void TheGracePeriodKeepsAccessButIsNotEntitlementPastExpiry()
        {
            var data = GooglePlaySubscriptionMapping.Map(Purchase("SUBSCRIPTION_STATE_IN_GRACE_PERIOD", "GPA.1", DateTimeOffset.UtcNow.AddDays(-1)))!;

            Assert.False(data.IsEntitled(DateTimeOffset.UtcNow));
        }

        private static SubscriptionPurchaseV2 Purchase(string state, string orderId, DateTimeOffset expiry) => new()
        {
            SubscriptionState = state,
            AcknowledgementState = "ACKNOWLEDGEMENT_STATE_ACKNOWLEDGED",
            LineItems =
            [
                new SubscriptionPurchaseLineItem
                {
                    ProductId = "gamatrain_pro",
                    ExpiryTimeDateTimeOffset = expiry,
                    LatestSuccessfulOrderId = orderId,
                    OfferDetails = new OfferDetails { BasePlanId = "monthly" },
                    AutoRenewingPlan = new AutoRenewingPlan { AutoRenewEnabled = true },
                },
            ],
        };
    }
}
