namespace GamaEdtech.Infrastructure.Provider.PaymentGateway
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.IO;
    using System.Text;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.HttpProvider;
    using GamaEdtech.Common.Infrastructure;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using Stripe;
    using Stripe.Checkout;

    using static GamaEdtech.Common.Core.Constants;

    public sealed class StripePaymentGatewayProvider(Lazy<IConfiguration> configuration, Lazy<IHttpProvider> httpProvider, Lazy<IStringLocalizer<StripePaymentGatewayProvider>> localizer
        , Lazy<ILogger<StripePaymentGatewayProvider>> logger)
        : InfrastructureBase<StripePaymentGatewayProvider>(httpProvider, localizer, logger), IPaymentGatewayProvider, IRecurringPaymentGatewayProvider
    {
        public PaymentGateway ProviderType => PaymentGateway.Stripe;

        private RequestOptions RequestOptions => new()
        {
            ApiKey = configuration.Value.GetValue<string>("PaymentGateway:Stripe:ApiKey"),
            IdempotencyKey = Guid.NewGuid().ToString("N"),
        };

        public async Task<ResultData<CreateResponseDto>> CreateAsync([NotNull] CreateRequestDto requestDto)
        {
            try
            {
                if (requestDto.Currency != Currency.USD)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["NotSupportedCurrency"], }] };
                }

                var sessionOptions = new SessionCreateOptions
                {
                    Mode = "payment",
                    UiMode = "hosted_page",
                    SuccessUrl = requestDto.CallbackUrl + "?transactionId={CHECKOUT_SESSION_ID}",
                    CustomerEmail = requestDto.Email,
                    LineItems =
                    [
                        new()
                        {
                            Quantity = 1,
                            PriceData = new()
                            {
                                Currency = Currency.USD.Name,
                                UnitAmount = (long) requestDto.Amount * 100,   //to cent
                                ProductData = new()
                                {
                                    Name = requestDto.Title,
                                    Description = requestDto.Description,
                                }
                            },
                        }
                    ],
                    ClientReferenceId = requestDto.PaymentId.ToString(),
                };

                var session = await new SessionService().CreateAsync(sessionOptions, RequestOptions);

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Url = session.Url,
                        TransactionId = session.Id,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        // Unchanged for Mode = "subscription" sessions too: Stripe sets PaymentStatus = "paid" once the first
        // invoice is paid synchronously during checkout completion for a real (non-trial, non-$0) recurring
        // price - the only case this phase supports (trials are explicitly out of scope, see the
        // "Trial periods" backlog item). No subscription-mode-specific check needed here.
        public async Task<ResultData<VerifyResponseDto>> VerifyAsync([NotNull] VerifyRequestDto requestDto)
        {
            try
            {
                var session = await new SessionService().GetAsync(requestDto.TransactionId, requestOptions: RequestOptions);

                // The session must be the one created for this payment (both checkout kinds set ClientReferenceId to
                // the payment id). Without this, any paid session - say a cheap one never verified - could be
                // submitted against a different, pricier Pending payment and complete it.
                if (session?.ClientReferenceId != requestDto.PaymentId.ToString(CultureInfo.InvariantCulture))
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = Localizer.Value["PaymentMissMatch"], }] };
                }

                var paymentCompleted = session is not null && session.PaymentStatus.Equals("paid", StringComparison.OrdinalIgnoreCase);
                if (!paymentCompleted)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = Localizer.Value["PaymentHasBeenFailed"], }] };
                }

                VerifyResponseDto data = new()
                {
                    Mint = configuration.Value.GetValue<string>("PaymentGateway:UsdcMint"),
                    // Only set for a Mode = "subscription" session (session.SubscriptionId) - null for every
                    // ordinary Mode = "payment" top-up, which is the only kind this same method verified before
                    // native recurring billing existed. Null-forgiving: paymentCompleted being true already
                    // proved session is not null above (the same guarantee PaymentStatus below already relies on).
                    ExternalSubscriptionId = session!.SubscriptionId,
                    // Same null-for-non-subscription rule as ExternalSubscriptionId above - see its own doc
                    // comment for why the caller persists this instead of the Checkout Session id.
                    ExternalInvoiceId = session.InvoiceId,
                };
                return new(OperationResult.Succeeded)
                {
                    Data = data,
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        /// <summary>
        /// Creates a real Stripe Subscription (via Checkout in <c>Mode = "subscription"</c>) rather than a
        /// one-time charge - <paramref name="requestDto"/>.ExternalPriceId is already the resolved
        /// <see cref="Domain.Entity.SubscriptionPlanGatewayMapping.ExternalPlanId"/>; this method never looks up
        /// pricing/mapping itself. <see cref="Stripe.Checkout.SessionSubscriptionDataOptions.Metadata"/> carries
        /// <c>UserSubscriptionId</c> through to the created Subscription, and from there to every Invoice/event
        /// under it - the only way the webhook handler resolves which local subscription an event is about,
        /// with no new DB column needed.
        /// </summary>
        public async Task<ResultData<CreateResponseDto>> CreateSubscriptionCheckoutAsync([NotNull] CreateSubscriptionCheckoutRequestDto requestDto)
        {
            try
            {
                var sessionOptions = new SessionCreateOptions
                {
                    Mode = "subscription",
                    UiMode = "hosted_page",
                    SuccessUrl = requestDto.CallbackUrl + "?transactionId={CHECKOUT_SESSION_ID}",
                    CustomerEmail = requestDto.Email,
                    LineItems = [new() { Quantity = 1, Price = requestDto.ExternalPriceId, }],
                    ClientReferenceId = requestDto.PaymentId.ToString(),
                    SubscriptionData = new SessionSubscriptionDataOptions
                    {
                        Metadata = new Dictionary<string, string> { ["userSubscriptionId"] = requestDto.UserSubscriptionId.ToString(CultureInfo.InvariantCulture), },
                    },
                };

                // A checkout recovery offer or a sale campaign: the coupon is applied to the session, so Stripe's page
                // already shows the discounted first payment and the customer types nothing. Duration "once" leaves
                // renewals at full price.
                if (requestDto.DiscountPercent is int discountPercent)
                {
                    var (couponId, couponName) = requestDto.CampaignId is long campaignId
                        ? (string.Create(CultureInfo.InvariantCulture, $"campaign-{campaignId}-{discountPercent}-once"), CampaignCouponName(requestDto.CampaignTitle, discountPercent))
                        : (string.Create(CultureInfo.InvariantCulture, $"checkout-recovery-{discountPercent}-once"), string.Create(CultureInfo.InvariantCulture, $"{discountPercent}% off your first payment"));
                    sessionOptions.Discounts = [new() { Coupon = await GetOrCreateFirstPaymentCouponAsync(couponId, couponName, discountPercent), },];
                }

                var session = await new SessionService().CreateAsync(sessionOptions, RequestOptions);

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Url = session.Url,
                        TransactionId = session.Id,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        /// <summary>
        /// One Stripe coupon per fixed id (recovery: per percent; campaign: per campaign and percent), created the first
        /// time it is used. A fixed id makes it safe to race: if two checkouts create it at once, the loser finds it there.
        /// </summary>
        private async Task<string> GetOrCreateFirstPaymentCouponAsync(string couponId, string couponName, int discountPercent)
        {
            var service = new CouponService();
            try
            {
                return (await service.GetAsync(couponId, requestOptions: RequestOptions)).Id;
            }
            catch (StripeException exc) when (exc.StripeError?.Code == "resource_missing")
            {
                try
                {
                    return (await service.CreateAsync(new CouponCreateOptions
                    {
                        Id = couponId,
                        PercentOff = discountPercent,
                        Duration = "once",
                        Name = couponName,
                    }, RequestOptions)).Id;
                }
                catch (StripeException createExc) when (createExc.StripeError?.Code == "resource_already_exists")
                {
                    return couponId;
                }
            }
        }

        /// <summary>The coupon's name on Stripe's checkout page: "Black Friday: 30% off your first payment", cut to
        /// Stripe's 40-character limit (the title goes first, the percent always stays).</summary>
        private static string CampaignCouponName(string? title, int discountPercent)
        {
            var suffix = string.Create(CultureInfo.InvariantCulture, $": {discountPercent}% off first payment");
            var name = (title ?? "Sale").Trim();
            const int maxLength = 40;
            return (name.Length + suffix.Length > maxLength ? name[..Math.Max(1, maxLength - suffix.Length)].TrimEnd() : name) + suffix;
        }

        /// <summary>
        /// Reads the raw body/signature header itself, mirroring <c>ResendEmailProvider.ProccessInboundEmailAsync</c>'s
        /// buffering approach - never touches the database, <c>PaymentService</c> does all persistence based on
        /// the returned <see cref="RecurringWebhookEventDto"/>.
        /// </summary>
        public async Task<ResultData<RecurringWebhookEventDto>> ParseWebhookEventAsync([NotNull] HttpRequest request)
        {
            try
            {
                if (!request.Body.CanSeek)
                {
                    request.EnableBuffering();
                }
                request.Body.Position = 0;
                using var reader = new StreamReader(request.Body, Encoding.UTF8);
                var payload = await reader.ReadToEndAsync();
                request.Body.Position = 0;

                var signatureHeader = request.Headers["Stripe-Signature"].ToString();
                var secret = configuration.Value.GetValue<string>("PaymentGateway:Stripe:WebhookSecret");

                Event stripeEvent;
                try
                {
                    stripeEvent = EventUtility.ConstructEvent(payload, signatureHeader, secret);
                }
                catch (StripeException)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["InvalidSignature"], }] };
                }

                // A completed checkout - first subscription period or a points top-up. Until 2026-10-18 only the
                // browser's verify redirect completed these, so a customer who paid and closed the tab before the
                // redirect was charged and never got anything. "completed" with an unpaid status is a delayed payment
                // method still settling; its async_payment_succeeded/failed event follows.
                if (stripeEvent.Type is "checkout.session.completed" or "checkout.session.async_payment_succeeded"
                    && stripeEvent.Data.Object is Session { PaymentStatus: "paid" } completedSession)
                {
                    return new(OperationResult.Succeeded) { Data = new() { EventType = RecurringWebhookEventType.CheckoutCompleted, PaymentId = completedSession.ClientReferenceId.ValueOf<long?>(), ExternalTransactionId = completedSession.Id, } };
                }

                if (stripeEvent.Type is "checkout.session.expired" or "checkout.session.async_payment_failed"
                    && stripeEvent.Data.Object is Session failedSession)
                {
                    return new(OperationResult.Succeeded) { Data = new() { EventType = RecurringWebhookEventType.CheckoutFailed, PaymentId = failedSession.ClientReferenceId.ValueOf<long?>(), ExternalTransactionId = failedSession.Id, } };
                }

                // No "Events.InvoicePaid"-style constants class in this SDK version - Event.Type is a plain
                // string compared against Stripe's own literal event-type names. Stripe copies the
                // Subscription's own metadata onto every invoice under it (Invoice.Parent.SubscriptionDetails.
                // Metadata) - no separate fetch of the Subscription object needed just to read
                // UserSubscriptionId back out.
                //
                // BillingReason == "subscription_cycle" is what makes this a genuine renewal, as opposed to
                // "subscription_create" - the very first invoice of a brand-new subscription. That first
                // invoice.paid is deliberately treated as Ignored here: the client-driven verify ->
                // ActivateSubscriptionAsync path (unchanged, same as the one-time-payment flow before this
                // feature existed) already fully handles the first period - it records its own Payment row
                // (keyed by the Checkout Session id) and sets the initial ExpirationDate. Also reacting to the
                // first invoice.paid here would both double-record that same charge as a second Payment row
                // (keyed by the invoice id instead) and double-extend ExpirationDate on top of what activation
                // just set - found live while tracing through a 3-month test purchase end to end.
                //
                // BillingReason == "subscription_update" is the third case Stripe uses: an immediate plan/
                // interval switch's prorated invoice (SwitchSubscriptionPlanAsync, ProrationBehavior =
                // "always_invoice"). Matched separately from "subscription_cycle" above and mapped to
                // PlanChangeInvoicePaid, not InvoicePaid - previously unmatched entirely (fell to the Ignored
                // default below), so an upgrade's real Stripe charge never got recorded as a Payment row at all,
                // invisible in admin/payments - found live reviewing that report against a known real upgrade.
                RecurringWebhookEventDto data;
                if (stripeEvent.Type == "invoice.paid" && stripeEvent.Data.Object is Invoice { Parent.SubscriptionDetails: not null, BillingReason: "subscription_cycle" } invoice)
                {
                    var hasUserSubscriptionId = invoice.Parent.SubscriptionDetails.Metadata.TryGetValue("userSubscriptionId", out var invoiceUserSubscriptionId);
                    // The invoice's own first line item's Period.End - this app only ever creates a
                    // subscription with exactly one item (see GetSubscriptionStatusAsync's identical
                    // reasoning), so that line's period is the subscription's own new period, straight from
                    // the gateway - not recomputed locally via BillingInterval.CalculateEndDate, which drifts
                    // from real calendar months/years (see docs/business/subscriptions.md).
                    var periodEnd = invoice.Lines?.Data?.Count > 0 ? invoice.Lines.Data[0].Period?.End : null;
                    data = new()
                    {
                        EventType = RecurringWebhookEventType.InvoicePaid,
                        UserSubscriptionId = hasUserSubscriptionId ? invoiceUserSubscriptionId.ValueOf<long?>() : null,
                        ExternalTransactionId = invoice.Id,
                        Amount = invoice.AmountPaid / 100m,
                        PeriodEnd = periodEnd is null ? null : new DateTimeOffset(periodEnd.Value, TimeSpan.Zero),
                    };
                }
                else if (stripeEvent.Type == "invoice.paid" && stripeEvent.Data.Object is Invoice { Parent.SubscriptionDetails: not null, BillingReason: "subscription_update" } switchInvoice)
                {
                    var switchMetadata = switchInvoice.Parent.SubscriptionDetails.Metadata;
                    var hasUserSubscriptionId = switchMetadata.TryGetValue("userSubscriptionId", out var switchInvoiceUserSubscriptionId);

                    // Set by SwitchSubscriptionPlanAsync at request time (this method's own doc comment) so a
                    // charge that was still pending/declined then, and only succeeds later on one of Stripe's
                    // own retries, still has a target plan for HandlePlanChangeInvoicePaidAsync to apply -
                    // absent (an older invoice predating this field, or metadata that failed to write) simply
                    // means there's nothing to apply, same as before this existed.
                    var hasTargetPlan = switchMetadata.TryGetValue("targetSubscriptionPlanId", out var targetPlanIdValue);
                    var hasTargetPrice = switchMetadata.TryGetValue("targetPricePaid", out var targetPriceValue);
                    BillingInterval? targetInterval = null;
                    if (switchMetadata.TryGetValue("targetBillingInterval", out var targetIntervalValue))
                    {
                        _ = targetIntervalValue.TryGetFromNameOrValue<BillingInterval, byte>(out targetInterval);
                    }

                    data = new()
                    {
                        EventType = RecurringWebhookEventType.PlanChangeInvoicePaid,
                        UserSubscriptionId = hasUserSubscriptionId ? switchInvoiceUserSubscriptionId.ValueOf<long?>() : null,
                        ExternalTransactionId = switchInvoice.Id,
                        Amount = switchInvoice.AmountPaid / 100m,
                        TargetSubscriptionPlanId = hasTargetPlan ? targetPlanIdValue.ValueOf<long?>() : null,
                        TargetPricePaid = hasTargetPrice ? targetPriceValue.ValueOf<decimal?>() : null,
                        TargetBillingInterval = targetInterval,
                    };
                }
                else if (stripeEvent.Type == "customer.subscription.deleted" && stripeEvent.Data.Object is Subscription endedSubscription)
                {
                    var hasUserSubscriptionId = endedSubscription.Metadata.TryGetValue("userSubscriptionId", out var endedUserSubscriptionId);
                    data = new() { EventType = RecurringWebhookEventType.SubscriptionEnded, UserSubscriptionId = hasUserSubscriptionId ? endedUserSubscriptionId.ValueOf<long?>() : null, };
                }
                // Unlike InvoicePaid above, not restricted to BillingReason == "subscription_cycle" - a failed
                // first-period invoice ("subscription_create") is just as worth surfacing, and there's no
                // double-recording risk here to guard against (PaymentFailed never writes a Payment row or
                // touches ExpirationDate, only a visibility timestamp - see HandlePaymentFailedAsync).
                else if (stripeEvent.Type == "invoice.payment_failed" && stripeEvent.Data.Object is Invoice { Parent.SubscriptionDetails: not null } failedInvoice)
                {
                    var hasUserSubscriptionId = failedInvoice.Parent.SubscriptionDetails.Metadata.TryGetValue("userSubscriptionId", out var failedUserSubscriptionId);
                    data = new() { EventType = RecurringWebhookEventType.PaymentFailed, UserSubscriptionId = hasUserSubscriptionId ? failedUserSubscriptionId.ValueOf<long?>() : null, };
                }
                else
                {
                    data = new() { EventType = RecurringWebhookEventType.Ignored, };
                }

                return new(OperationResult.Succeeded) { Data = data };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<bool>> CancelSubscriptionAsync([NotNull] string externalSubscriptionId)
        {
            try
            {
                // A pending downgrade schedule (if any) implies stopping the subscription at a *later*
                // boundary than the schedule expects, so release it back to a plain subscription first -
                // cancellation wins over any pending plan switch.
                await ReleaseScheduleIfAttachedAsync(externalSubscriptionId);

                _ = await new Stripe.SubscriptionService().UpdateAsync(externalSubscriptionId, new SubscriptionUpdateOptions
                {
                    CancelAtPeriodEnd = true,
                }, RequestOptions);

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<bool>> ResumeSubscriptionAsync([NotNull] string externalSubscriptionId)
        {
            try
            {
                // Deliberately does NOT release an attached schedule (unlike CancelSubscriptionAsync) - by the
                // time a cancellation exists to resume, CancelSubscriptionAsync already released any schedule
                // that was there. A schedule attached here instead means a downgrade is separately pending
                // (unrelated to cancellation) and must be left alone - a schedule-attached subscription still
                // honors a plain CancelAtPeriodEnd update fine, this is only the earlier concern about a price
                // *item* update not being honored while scheduled (see SwitchSubscriptionPlanAsync).
                _ = await new Stripe.SubscriptionService().UpdateAsync(externalSubscriptionId, new SubscriptionUpdateOptions
                {
                    CancelAtPeriodEnd = false,
                }, RequestOptions);

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<bool>> TerminateSubscriptionAsync([NotNull] string externalSubscriptionId)
        {
            try
            {
                var subscription = await new Stripe.SubscriptionService().GetAsync(externalSubscriptionId, requestOptions: RequestOptions);
                if (!string.IsNullOrEmpty(subscription.ScheduleId))
                {
                    // A schedule-attached subscription is cancelled through the schedule itself, not the
                    // plain Subscription API - cancelling the schedule cancels the underlying subscription too.
                    _ = await new SubscriptionScheduleService().CancelAsync(subscription.ScheduleId, null, RequestOptions);
                }
                else
                {
                    _ = await new Stripe.SubscriptionService().CancelAsync(externalSubscriptionId, null, RequestOptions);
                }

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<RefundPaymentResultDto>> RefundPaymentAsync(long paymentId, [NotNull] string externalTransactionId)
        {
            try
            {
                var paymentIntentId = await PaidPaymentIntentIdAsync(externalTransactionId);
                if (paymentIntentId is null)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["PaymentNotRefundable"], }] };
                }

                // Stripe forgets an idempotency key after a day, so what was already given back is read first.
                var refundService = new RefundService();
                var paymentIntent = await new PaymentIntentService().GetAsync(paymentIntentId, requestOptions: RequestOptions);
                var refunds = (await refundService.ListAsync(new() { PaymentIntent = paymentIntentId, Limit = 100, }, RequestOptions)).Data;
                var given = refunds.Where(t => t.Status is not ("failed" or "canceled")).ToList();
                var remaining = paymentIntent.AmountReceived - given.Sum(t => t.Amount);
                if (remaining <= 0)
                {
                    return given.Count > 0
                        ? new(OperationResult.Succeeded) { Data = new() { RefundTransactionId = given[0].Id, Amount = given.Sum(t => t.Amount) / 100m, } }
                        : new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["PaymentNotRefundable"], }] };
                }

                // A fixed key, so a double click or a retry is the same refund to Stripe; it changes only after an
                // attempt that Stripe itself reports as failed, which would otherwise be replayed.
                var refund = await refundService.CreateAsync(new()
                {
                    PaymentIntent = paymentIntentId,
                    Reason = "requested_by_customer",
                    Metadata = new() { ["paymentId"] = paymentId.ToString(CultureInfo.InvariantCulture), },
                }, new()
                {
                    ApiKey = RequestOptions.ApiKey,
                    IdempotencyKey = string.Create(CultureInfo.InvariantCulture, $"payment-refund-{paymentId}-{refunds.Count - given.Count}"),
                });

                // "pending" is accepted: the money is on its way (Stripe finishes some payment methods later).
                return refund.Status is "succeeded" or "pending"
                    ? new(OperationResult.Succeeded) { Data = new() { RefundTransactionId = refund.Id, Amount = (given.Sum(t => t.Amount) + refund.Amount) / 100m, } }
                    : new(OperationResult.Failed) { Errors = [new() { Message = Localizer.Value["PaymentRefundFailed"], }] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        /// <summary>The PaymentIntent that paid a recorded transaction: an invoice (in_...), or a Checkout Session (cs_...) on older rows.</summary>
        private async Task<string?> PaidPaymentIntentIdAsync(string externalTransactionId)
        {
            var invoiceId = externalTransactionId;
            if (externalTransactionId.StartsWith("cs_", StringComparison.Ordinal))
            {
                var session = await new SessionService().GetAsync(externalTransactionId, requestOptions: RequestOptions);
                if (session.InvoiceId is null)
                {
                    return session.PaymentIntentId;
                }

                invoiceId = session.InvoiceId;
            }

            var payments = await new InvoicePaymentService().ListAsync(new() { Invoice = invoiceId, Status = "paid", }, RequestOptions);
            return payments.Data.Select(t => t.Payment?.PaymentIntentId).FirstOrDefault(t => t is not null);
        }

        public async Task<ResultData<SwitchSubscriptionPlanResultDto>> SwitchSubscriptionPlanAsync(
            [NotNull] string externalSubscriptionId, [NotNull] string newExternalPriceId, bool immediate,
            long targetSubscriptionPlanId, decimal targetPricePaid, [NotNull] BillingInterval targetBillingInterval)
        {
            try
            {
                var subscriptionService = new Stripe.SubscriptionService();
                var subscription = await subscriptionService.GetAsync(externalSubscriptionId, requestOptions: RequestOptions);
                var item = subscription.Items.Data[0];
                var paymentConfirmed = true;
                var paymentProcessing = false;
                string? paymentActionUrl = null;
                string? failureReason = null;

                if (immediate)
                {
                    // A plain item update on a schedule-attached subscription isn't honored the way an
                    // upgrade needs (bill now) - release the schedule first, same as Cancel/Resume above.
                    await ReleaseScheduleIfAttachedAsync(externalSubscriptionId);

                    var updated = await subscriptionService.UpdateAsync(externalSubscriptionId, new SubscriptionUpdateOptions
                    {
                        Items = [new SubscriptionItemOptions { Id = item.Id, Price = newExternalPriceId }],
                        // Invoices the prorated difference immediately, rather than folding it into the next
                        // regular invoice - matches "upgrade takes effect now, pay the difference now."
                        ProrationBehavior = "always_invoice",
                        Expand = ["latest_invoice"],
                        // Stripe merges metadata per-key on update, so this doesn't disturb the existing
                        // userSubscriptionId key set at checkout time - it's copied onto every invoice this
                        // subscription generates (Invoice.Parent.SubscriptionDetails.Metadata), which is how
                        // ParseWebhookEventAsync reads these back without a separate fetch, in case request-time
                        // confirmation below can't apply the switch itself yet (see this method's own doc
                        // comment on the interface).
                        Metadata = new Dictionary<string, string>
                        {
                            ["targetSubscriptionPlanId"] = targetSubscriptionPlanId.ToString(CultureInfo.InvariantCulture),
                            ["targetPricePaid"] = targetPricePaid.ToString(CultureInfo.InvariantCulture),
                            ["targetBillingInterval"] = targetBillingInterval.Value.ToString(CultureInfo.InvariantCulture),
                        },
                    }, RequestOptions);

                    // Found live in production (2026-09): this call itself reports success as soon as the price
                    // change is accepted -- that's a separate, earlier outcome from whether the resulting
                    // proration invoice's charge actually collected. Checking the invoice's own Status is what
                    // tells us the real outcome; a caller that applied the plan/quota upgrade unconditionally on
                    // just this call succeeding granted a higher tier a user's card had actually declined
                    // paying for, with nothing to reverse it. "paid" is the only status that means the money
                    // moved - anything else (still "open" and retrying, "uncollectible" once retries exhaust,
                    // or no invoice at all) must not be treated as confirmed.
                    paymentConfirmed = updated.LatestInvoice?.Status == "paid";
                    var paymentIntentStatus = paymentConfirmed ? null : await LatestInvoicePaymentIntentStatusAsync(updated.LatestInvoice?.Id);
                    if (paymentIntentStatus == "requires_action" && !string.IsNullOrEmpty(updated.LatestInvoice?.HostedInvoiceUrl))
                    {
                        // Found live 2026-10-14 (an Indian card): the bank wants the customer to authenticate this
                        // off-session charge (3-D Secure / OTP). Stripe's retries can't do that for them, and this
                        // app has no Stripe.js to run the PaymentIntent's next_action, so hand back Stripe's hosted
                        // invoice page, which does. invoice.paid applies the switch once they complete it.
                        paymentActionUrl = updated.LatestInvoice.HostedInvoiceUrl;
                        failureReason = "Your bank needs you to confirm this payment. Open the payment page to confirm it - your plan will switch as soon as it's paid.";
                    }
                    else if (paymentIntentStatus == "processing")
                    {
                        // Not a decline: the bank accepted the payment but hasn't confirmed the funds yet (Stripe:
                        // "can take up to 4 business days", common for Indian cards). Telling the user to check
                        // their card only invites a retry; invoice.paid applies the switch once it confirms.
                        paymentProcessing = true;
                        failureReason = "Your payment is being processed by your bank. Your plan will switch automatically once it's confirmed, which can take a few business days - there's no need to try again.";
                    }
                    else if (!paymentConfirmed)
                    {
                        // Smart Retries schedules a future attempt after almost any decline, so at the moment of
                        // this synchronous call the invoice is essentially always still "open" with another
                        // attempt pending, not yet a final, no-more-retries failure - this can't reliably
                        // distinguish "will succeed on retry" from "doomed", so the message stays honest about
                        // that rather than confidently declaring a final failure this call can't actually see.
                        failureReason = "Payment could not be completed immediately. Please check your card details -- your plan will update automatically once payment succeeds, or you can try again.";
                    }
                }
                else
                {
                    // Deferring a price change to period-end isn't a flag on a plain Subscription update -
                    // ProrationBehavior=None still applies the new price immediately, it only skips the
                    // proration invoice line. Stripe's documented mechanism for this is a 2-phase Subscription
                    // Schedule: phase 0 keeps the current price through the current period end, phase 1 (open-
                    // ended, no EndDate/Duration) starts the new price - Stripe flips the item at that boundary
                    // itself, before generating that period's invoice.
                    var scheduleService = new SubscriptionScheduleService();
                    SubscriptionSchedulePhase currentPhase;
                    string scheduleId;
                    if (string.IsNullOrEmpty(subscription.ScheduleId))
                    {
                        var schedule = await scheduleService.CreateAsync(new SubscriptionScheduleCreateOptions
                        {
                            FromSubscription = externalSubscriptionId,
                        }, RequestOptions);
                        scheduleId = schedule.Id;
                        currentPhase = schedule.Phases[0];
                    }
                    else
                    {
                        // Already schedule-attached (e.g. a prior downgrade request being changed) - reuse its
                        // existing current phase rather than creating a second schedule.
                        scheduleId = subscription.ScheduleId;
                        var schedule = await scheduleService.GetAsync(scheduleId, requestOptions: RequestOptions);
                        currentPhase = schedule.Phases[0];
                    }

                    _ = await scheduleService.UpdateAsync(scheduleId, new SubscriptionScheduleUpdateOptions
                    {
                        EndBehavior = "release",
                        Phases =
                        [
                            new SubscriptionSchedulePhaseOptions
                            {
                                StartDate = currentPhase.StartDate,
                                EndDate = currentPhase.EndDate,
                                Items = [new SubscriptionSchedulePhaseItemOptions { Price = item.Price.Id, Quantity = 1 }],
                            },
                            new SubscriptionSchedulePhaseOptions
                            {
                                // No EndDate/Duration - open-ended, continues indefinitely once reached.
                                Items = [new SubscriptionSchedulePhaseItemOptions { Price = newExternalPriceId, Quantity = 1 }],
                            },
                        ],
                    }, RequestOptions);
                }

                return new(OperationResult.Succeeded) { Data = new() { PaymentConfirmed = paymentConfirmed, PaymentProcessing = paymentProcessing, PaymentActionUrl = paymentActionUrl, FailureReason = failureReason } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = null, Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<decimal>> PreviewSwitchSubscriptionPlanAsync([NotNull] string externalSubscriptionId, [NotNull] string newExternalPriceId)
        {
            try
            {
                var subscriptionService = new Stripe.SubscriptionService();
                var subscription = await subscriptionService.GetAsync(externalSubscriptionId, requestOptions: RequestOptions);
                var item = subscription.Items.Data[0];

                // Same item swap and always-invoice proration behavior as the real immediate switch, but through
                // the dedicated preview endpoint - Stripe computes the exact same proration without creating,
                // finalizing, or charging anything. AmountDue (not Total) deliberately - it accounts for any
                // existing credit balance on the customer, so it's what would actually be charged to the card,
                // not just the raw line-item total.
                var preview = await new Stripe.InvoiceService().CreatePreviewAsync(new InvoiceCreatePreviewOptions
                {
                    Subscription = externalSubscriptionId,
                    SubscriptionDetails = new InvoiceSubscriptionDetailsOptions
                    {
                        Items = [new InvoiceSubscriptionDetailsItemOptions { Id = item.Id, Price = newExternalPriceId }],
                        ProrationBehavior = "always_invoice",
                    },
                }, RequestOptions);

                // Stripe amounts are in the currency's smallest unit (cents for USD) - same convention CreateAsync
                // converts the other direction (UnitAmount = Amount * 100) elsewhere in this file.
                return new(OperationResult.Succeeded) { Data = preview.AmountDue / 100m };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = 0, Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<SubscriptionStatusResponseDto>> GetSubscriptionStatusAsync([NotNull] string externalSubscriptionId)
        {
            try
            {
                // Expand latest_invoice (not just its id) - the reconciling caller (SubscriptionQuotaService.
                // SyncExpirationFromGatewayAsync) needs the invoice's own BillingReason to tell a genuinely
                // missed renewal ("subscription_cycle") apart from the first invoice or a plan switch's proration
                // invoice, and its AmountPaid to record what was really charged - see LatestInvoiceIsRenewal's
                // own doc comment.
                var subscription = await new Stripe.SubscriptionService().GetAsync(externalSubscriptionId,
                    new SubscriptionGetOptions { Expand = ["latest_invoice"] }, RequestOptions);

                // CurrentPeriodEnd moved from the top-level Subscription to each SubscriptionItem in this SDK
                // version - this app only ever creates a subscription with exactly one item (see
                // CreateSubscriptionCheckoutAsync/SwitchSubscriptionPlanAsync, both index [0] the same way), so
                // that item's period is the subscription's own period.
                var item = subscription.Items?.Data?.Count > 0 ? subscription.Items.Data[0] : null;

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Status = subscription.Status,
                        // Deliberately "active" only - not "trialing" (out of scope for this app) or
                        // "past_due" (already, deliberately, treated as usable only until the local
                        // ExpirationDate regardless of gateway status - see IsActive's own doc comment).
                        IsActive = subscription.Status == "active",
                        CurrentPeriodEnd = item is null ? null : new DateTimeOffset(item.CurrentPeriodEnd, TimeSpan.Zero),
                        LatestInvoiceId = subscription.LatestInvoice?.Id ?? subscription.LatestInvoiceId,
                        LatestInvoiceIsRenewal = subscription.LatestInvoice?.BillingReason == "subscription_cycle",
                        LatestInvoiceIsPaid = subscription.LatestInvoice?.Status == "paid",
                        LatestInvoiceAmountPaid = subscription.LatestInvoice is null ? null : subscription.LatestInvoice.AmountPaid / 100m,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        /// <summary>Releases (detaches) any Subscription Schedule attached to this subscription, if one exists - a safe no-op otherwise. Shared by Cancel/Resume/Switch's immediate path, all of which need a plain (non-scheduled) subscription to act on directly.</summary>
        private async Task ReleaseScheduleIfAttachedAsync(string externalSubscriptionId)
        {
            var subscription = await new Stripe.SubscriptionService().GetAsync(externalSubscriptionId, requestOptions: RequestOptions);
            if (!string.IsNullOrEmpty(subscription.ScheduleId))
            {
                _ = await new SubscriptionScheduleService().ReleaseAsync(subscription.ScheduleId, null, RequestOptions);
            }
        }

        // Stripe attaches a customer to a Checkout Session as soon as a card is submitted (seen in test mode, 2026-12-29), so a
        // session without one was left without trying. The reason is read from the charge, not the PaymentIntent: when the
        // session expires Stripe cancels the PaymentIntent and clears its last_payment_error, but the charge keeps its outcome.
        public async Task<ResultData<CheckoutOutcomeDto>> GetCheckoutOutcomeAsync([NotNull] string transactionId)
        {
            try
            {
                var customerId = transactionId.StartsWith("in_", StringComparison.Ordinal)
                    ? (await new InvoiceService().GetAsync(transactionId, requestOptions: RequestOptions)).CustomerId
                    : (await new SessionService().GetAsync(transactionId, requestOptions: RequestOptions)).CustomerId;

                if (string.IsNullOrEmpty(customerId))
                {
                    return new(OperationResult.Succeeded) { Data = new() };
                }

                var intents = await new PaymentIntentService().ListAsync(new PaymentIntentListOptions
                {
                    Customer = customerId,
                    Limit = 100,
                    Expand = ["data.latest_charge"],
                }, RequestOptions);

                return new(OperationResult.Succeeded) { Data = ToCheckoutOutcome(intents.Data) };
            }
            catch (StripeException exc) when (exc.HttpStatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.BadRequest)
            {
                return new(OperationResult.NotFound) { Errors = [new() { Message = exc.Message, }] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        /// <summary>
        /// Reads the outcome from the customer's PaymentIntents (newest first, latest charge expanded). A submitted card with no
        /// charge at all is a bank confirmation (3-D Secure) that was failed or left unfinished: the bank was never asked for the money.
        /// </summary>
        public static CheckoutOutcomeDto ToCheckoutOutcome([NotNull] IReadOnlyCollection<PaymentIntent> intents)
        {
            const string authenticationIncomplete = "authentication_incomplete";
            if (intents.Count == 0)
            {
                return new();
            }

            var charges = intents.Select(t => t.LatestCharge).Where(t => t is not null).ToList();
            var paid = charges.Find(t => t.Paid);
            var last = paid ?? charges.FirstOrDefault();
            var refusal = last is null ? authenticationIncomplete : last.Outcome?.Reason ?? last.FailureCode;
            return new()
            {
                TriedCard = true,
                DeclineCode = paid is null ? refusal : null,
                CardCountry = last?.PaymentMethodDetails?.Card?.Country,
            };
        }

        /// <summary>
        /// The status of the unpaid invoice's PaymentIntent (see https://docs.stripe.com/payments/payment-intents/verifying-status):
        /// "requires_action" (the bank wants the customer to authenticate), "processing" (accepted, funds not yet
        /// confirmed) or a decline's "requires_payment_method". Only picks the message for an unpaid switch, so a
        /// failed lookup is logged and returns null rather than failing a switch whose price change Stripe has
        /// already applied.
        /// </summary>
        private async Task<string?> LatestInvoicePaymentIntentStatusAsync(string? invoiceId)
        {
            if (string.IsNullOrEmpty(invoiceId))
            {
                return null;
            }

            try
            {
                var payments = await new InvoicePaymentService().ListAsync(new InvoicePaymentListOptions
                {
                    Invoice = invoiceId,
                    Expand = ["data.payment.payment_intent"],
                }, RequestOptions);
                return payments.Data.Select(t => t.Payment?.PaymentIntent?.Status).FirstOrDefault(t => t is not null);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return null;
            }
        }
    }
}
