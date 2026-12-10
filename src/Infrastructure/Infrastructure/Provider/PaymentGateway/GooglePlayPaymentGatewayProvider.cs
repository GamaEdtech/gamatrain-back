namespace GamaEdtech.Infrastructure.Provider.PaymentGateway
{
    using System;
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.HttpProvider;
    using GamaEdtech.Common.Infrastructure;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Google.Apis.AndroidPublisher.v3;
    using Google.Apis.AndroidPublisher.v3.Data;
    using Google.Apis.Auth.OAuth2;
    using Google.Apis.Services;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Google Play Billing for the Android app (docs/business/subscriptions.md, "Google Play subscriptions"). Purchases
    /// happen in the app; this reads them through the Google Play Developer API with a service account whose key file
    /// stays on the server (<c>PaymentGateway:GooglePlay:ServiceAccountKeyFile</c>, a path, never the key itself in a
    /// settings file). As a recurring provider it answers renewal checks and cancels; it never starts a checkout or
    /// switches a plan, which the user does in Google Play.
    /// </summary>
    public sealed class GooglePlayPaymentGatewayProvider(Lazy<IConfiguration> configuration, Lazy<IHttpProvider> httpProvider
        , Lazy<IStringLocalizer<GooglePlayPaymentGatewayProvider>> localizer, Lazy<ILogger<GooglePlayPaymentGatewayProvider>> logger)
        : InfrastructureBase<GooglePlayPaymentGatewayProvider>(httpProvider, localizer, logger), IRecurringPaymentGatewayProvider, IAppStoreBillingProvider, IDisposable
    {
        private AndroidPublisherService? service;

        public PaymentGateway ProviderType => PaymentGateway.GooglePlay;

        private string? PackageName => configuration.Value.GetValue<string>("PaymentGateway:GooglePlay:PackageName");

        public async Task<ResultData<StoreSubscriptionPurchaseDto>> GetSubscriptionPurchaseAsync([NotNull] string purchaseToken)
        {
            try
            {
                var publisher = await GetServiceAsync();
                if (publisher is null)
                {
                    return NotConfigured<StoreSubscriptionPurchaseDto>();
                }

                var purchase = await publisher.Purchases.Subscriptionsv2.Get(PackageName, purchaseToken).ExecuteAsync();
                var data = GooglePlaySubscriptionMapping.Map(purchase);
                return data is null
                    ? new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["GooglePlayPurchaseNotFound"] }] }
                    : new(OperationResult.Succeeded) { Data = data };
            }
            catch (Google.GoogleApiException exc) when (exc.HttpStatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Gone)
            {
                // A made-up, foreign or expired token: answered like a missing purchase, never as a server error.
                Logger.Value.LogWarning(exc, "Google Play rejected a purchase token ({Status})", exc.HttpStatusCode);
                return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["GooglePlayPurchaseNotFound"] }] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = Localizer.Value["GooglePlayUnavailable"] }] };
            }
        }

        public async Task<ResultData<bool>> AcknowledgeSubscriptionAsync([NotNull] string productId, [NotNull] string purchaseToken)
        {
            try
            {
                var publisher = await GetServiceAsync();
                if (publisher is null)
                {
                    return NotConfigured<bool>();
                }

                _ = await publisher.Purchases.Subscriptions.Acknowledge(new SubscriptionPurchasesAcknowledgeRequest(), PackageName, productId, purchaseToken).ExecuteAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = Localizer.Value["GooglePlayUnavailable"] }] };
            }
        }

        public async Task<ResultData<SubscriptionStatusResponseDto>> GetSubscriptionStatusAsync([NotNull] string externalSubscriptionId)
        {
            var purchase = await GetSubscriptionPurchaseAsync(externalSubscriptionId);
            return purchase.OperationResult is OperationResult.Succeeded && purchase.Data is not null
                ? new(OperationResult.Succeeded) { Data = GooglePlaySubscriptionMapping.ToStatus(purchase.Data) }
                : new(purchase.OperationResult) { Errors = purchase.Errors };
        }

        /// <summary>Turns auto-renew off; the user keeps the period already paid for, as with Stripe's cancel at period end.</summary>
        public Task<ResultData<bool>> CancelSubscriptionAsync([NotNull] string externalSubscriptionId) =>
            CancelAsync(externalSubscriptionId, "USER_REQUESTED_STOP_RENEWALS");

        /// <summary>
        /// Stops any further charge. Google Play has no "end it now without a refund": its revoke refunds the user, so this
        /// only stops the renewals, and the local row is ended by the caller. Refunds are done in the Play Console.
        /// </summary>
        public Task<ResultData<bool>> TerminateSubscriptionAsync([NotNull] string externalSubscriptionId) =>
            CancelAsync(externalSubscriptionId, "DEVELOPER_REQUESTED_STOP_PAYMENTS");

        /// <summary>Google Play only lets the user restore a cancelled subscription, in the Play Store.</summary>
        public Task<ResultData<bool>> ResumeSubscriptionAsync([NotNull] string externalSubscriptionId) =>
            Task.FromResult(ManagedInGooglePlay<bool>());

        public Task<ResultData<SwitchSubscriptionPlanResultDto>> SwitchSubscriptionPlanAsync([NotNull] string externalSubscriptionId, [NotNull] string newExternalPriceId, bool immediate,
            long targetSubscriptionPlanId, decimal targetPricePaid, [NotNull] BillingInterval targetBillingInterval) =>
            Task.FromResult(ManagedInGooglePlay<SwitchSubscriptionPlanResultDto>());

        public Task<ResultData<decimal>> PreviewSwitchSubscriptionPlanAsync([NotNull] string externalSubscriptionId, [NotNull] string newExternalPriceId) =>
            Task.FromResult(ManagedInGooglePlay<decimal>());

        /// <summary>A Google Play purchase starts in the app, never in a checkout this backend opens.</summary>
        public Task<ResultData<CreateResponseDto>> CreateSubscriptionCheckoutAsync([NotNull] CreateSubscriptionCheckoutRequestDto requestDto) =>
            Task.FromResult(new ResultData<CreateResponseDto>(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["GooglePlayPurchaseInApp"] }] });

        /// <summary>Google Play's real-time notifications are not handled yet; renewals are caught by the expiry job's status check.</summary>
        public Task<ResultData<RecurringWebhookEventDto>> ParseWebhookEventAsync([NotNull] HttpRequest request) =>
            Task.FromResult(new ResultData<RecurringWebhookEventDto>(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["GooglePlayNotificationsNotSupported"] }] });

        private async Task<ResultData<bool>> CancelAsync(string purchaseToken, string cancellationType)
        {
            try
            {
                var publisher = await GetServiceAsync();
                if (publisher is null)
                {
                    return NotConfigured<bool>();
                }

                _ = await publisher.Purchases.Subscriptionsv2.Cancel(new CancelSubscriptionPurchaseRequest
                {
                    CancellationContext = new CancellationContext { CancellationType = cancellationType },
                }, PackageName, purchaseToken).ExecuteAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = Localizer.Value["GooglePlayUnavailable"] }] };
            }
        }

        private async Task<AndroidPublisherService?> GetServiceAsync()
        {
            if (service is not null)
            {
                return service;
            }

            var keyFile = configuration.Value.GetValue<string>("PaymentGateway:GooglePlay:ServiceAccountKeyFile");
            if (string.IsNullOrWhiteSpace(keyFile) || string.IsNullOrWhiteSpace(PackageName))
            {
                return null;
            }

            var account = await CredentialFactory.FromFileAsync<ServiceAccountCredential>(keyFile, CancellationToken.None);
            service = new AndroidPublisherService(new BaseClientService.Initializer
            {
                HttpClientInitializer = GoogleCredential.FromServiceAccountCredential(account).CreateScoped(AndroidPublisherService.Scope.Androidpublisher),
                ApplicationName = "GamaTrain",
            });
            return service;
        }

        public void Dispose() => service?.Dispose();

        private ResultData<T> NotConfigured<T>()
        {
            Logger.Value.LogError("Google Play Billing is not configured (PaymentGateway:GooglePlay)");
            return new(OperationResult.Failed) { Errors = [new() { Message = Localizer.Value["GooglePlayUnavailable"] }] };
        }

        private ResultData<T> ManagedInGooglePlay<T>() =>
            new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["ManagedInGooglePlay"] }] };
    }

    /// <summary>Maps the Google Play Developer API's subscription purchase to the store DTO. Pure, so it is tested on its own.</summary>
    internal static class GooglePlaySubscriptionMapping
    {
        internal static StoreSubscriptionPurchaseDto? Map(SubscriptionPurchaseV2? purchase)
        {
            var item = purchase?.LineItems?.FirstOrDefault();
            return purchase is null || item?.ProductId is null ? null : new()
            {
                State = purchase.SubscriptionState switch
                {
                    "SUBSCRIPTION_STATE_PENDING" => StoreSubscriptionState.Pending,
                    "SUBSCRIPTION_STATE_ACTIVE" => StoreSubscriptionState.Active,
                    "SUBSCRIPTION_STATE_IN_GRACE_PERIOD" => StoreSubscriptionState.InGracePeriod,
                    "SUBSCRIPTION_STATE_ON_HOLD" => StoreSubscriptionState.OnHold,
                    "SUBSCRIPTION_STATE_PAUSED" => StoreSubscriptionState.Paused,
                    "SUBSCRIPTION_STATE_CANCELED" => StoreSubscriptionState.Canceled,
                    "SUBSCRIPTION_STATE_EXPIRED" => StoreSubscriptionState.Expired,
                    "SUBSCRIPTION_STATE_PENDING_PURCHASE_CANCELED" => StoreSubscriptionState.PendingPurchaseCanceled,
                    _ => StoreSubscriptionState.Unknown,
                },
                ProductId = item.ProductId,
                BasePlanId = item.OfferDetails?.BasePlanId,
                StartTime = purchase.StartTimeDateTimeOffset,
                ExpiryTime = item.ExpiryTimeDateTimeOffset,
                LatestOrderId = item.LatestSuccessfulOrderId,
                LinkedPurchaseToken = purchase.LinkedPurchaseToken,
                Acknowledged = purchase.AcknowledgementState == "ACKNOWLEDGEMENT_STATE_ACKNOWLEDGED",
                AutoRenewing = item.AutoRenewingPlan?.AutoRenewEnabled == true,
                TestPurchase = purchase.TestPurchase is not null,
            };
        }

        /// <summary>
        /// The renewal check's view. Active: paid through the expiry time (auto-renew on or off) or in Google's grace period,
        /// where the user keeps access while Google retries. The grace period's order isn't a paid renewal, so nothing is
        /// recorded or reset for it. A renewal order is the first order id plus "..N".
        /// </summary>
        internal static SubscriptionStatusResponseDto ToStatus(StoreSubscriptionPurchaseDto purchase)
        {
            var paid = purchase.State is StoreSubscriptionState.Active or StoreSubscriptionState.Canceled;
            return new()
            {
                Status = purchase.State.ToString(),
                IsActive = paid || purchase.State is StoreSubscriptionState.InGracePeriod,
                CurrentPeriodEnd = purchase.ExpiryTime,
                LatestInvoiceId = purchase.LatestOrderId,
                LatestInvoiceIsRenewal = purchase.LatestOrderId?.Contains("..", StringComparison.Ordinal) == true,
                LatestInvoiceIsPaid = paid,
            };
        }
    }
}
