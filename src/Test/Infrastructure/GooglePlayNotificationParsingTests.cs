namespace GamaEdtech.Test.Infrastructure
{
    using System.Text;

    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Infrastructure.Provider.PaymentGateway;

    using Xunit;

    /// <summary>How a Pub/Sub push of a Google Play developer notification is read. The push token itself is checked before this.</summary>
    public class GooglePlayNotificationParsingTests
    {
        private const string Package = "com.gamatrain.app";

        [Fact]
        public void ASubscriptionNotificationNamesItsPurchaseToken()
        {
            var data = GooglePlayNotificationParsing.Parse(Push("""{"version":"1.0","packageName":"com.gamatrain.app","eventTimeMillis":"1","subscriptionNotification":{"version":"1.0","notificationType":2,"purchaseToken":"tok-1","subscriptionId":"gamatrain_pro"}}"""), Package);

            Assert.NotNull(data);
            Assert.Equal(RecurringWebhookEventType.StoreSubscriptionChanged, data.EventType);
            Assert.Equal("tok-1", data.ExternalSubscriptionId);
        }

        [Fact]
        public void ASubscriptionRefundNamesTokenAndOrder()
        {
            var data = GooglePlayNotificationParsing.Parse(Push("""{"packageName":"com.gamatrain.app","voidedPurchaseNotification":{"purchaseToken":"tok-1","orderId":"GPA.1-2-3-4..0","productType":1,"refundType":1}}"""), Package);

            Assert.NotNull(data);
            Assert.Equal(RecurringWebhookEventType.StorePurchaseRefunded, data.EventType);
            Assert.Equal("tok-1", data.ExternalSubscriptionId);
            Assert.Equal("GPA.1-2-3-4..0", data.ExternalTransactionId);
        }

        [Theory]
        [InlineData("""{"packageName":"com.gamatrain.app","testNotification":{"version":"1.0"}}""")]
        [InlineData("""{"packageName":"com.gamatrain.app","voidedPurchaseNotification":{"purchaseToken":"tok-1","orderId":"GPA.1","productType":2}}""")]
        [InlineData("""{"packageName":"com.gamatrain.app","oneTimeProductNotification":{"purchaseToken":"tok-1","sku":"x"}}""")]
        public void ATestOrUnsoldKindIsIgnored(string notification) =>
            Assert.Equal(RecurringWebhookEventType.Ignored, GooglePlayNotificationParsing.Parse(Push(notification), Package)!.EventType);

        [Fact]
        public void AnotherAppsNotificationIsNotRead() =>
            Assert.Null(GooglePlayNotificationParsing.Parse(Push("""{"packageName":"com.other.app","subscriptionNotification":{"purchaseToken":"tok-1"}}"""), Package));

        [Theory]
        [InlineData("not json")]
        [InlineData("""{"message":{}}""")]
        [InlineData("""{"message":{"data":"%%%"}}""")]
        public void AnUnreadableBodyIsNotRead(string body) =>
            Assert.Null(GooglePlayNotificationParsing.Parse(body, Package));

        private static string Push(string notification) =>
            $$"""{"message":{"data":"{{Convert.ToBase64String(Encoding.UTF8.GetBytes(notification))}}","messageId":"1"},"subscription":"projects/p/subscriptions/s"}""";
    }
}
