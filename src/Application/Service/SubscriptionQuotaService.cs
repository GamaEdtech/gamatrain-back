namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;

    using EntityFramework.Exceptions.Common;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    public class SubscriptionQuotaService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<SubscriptionQuotaService>> localizer, Lazy<ILogger<SubscriptionQuotaService>> logger
        , Lazy<IGenericFactory<IRecurringPaymentGatewayProvider, PaymentGateway>> recurringGatewayFactory, Lazy<ICampaignService> campaignService)
        : LocalizableServiceBase<SubscriptionQuotaService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), ISubscriptionQuotaService
    {
        public async Task<ResultData<bool>> ActivateSubscriptionAsync([NotNull] ActivateUserSubscriptionRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<UserSubscription>();

                var sub = await repository.GetManyQueryable(t => t.Id == requestDto.UserSubscriptionId)
                    .Select(t => new { t.SubscriptionPlanId, t.BillingInterval })
                    .FirstOrDefaultAsync();
                if (sub is null)
                {
                    return new(OperationResult.NotFound) { Data = false, Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                var start = DateTimeOffset.UtcNow;
                var end = sub.BillingInterval.CalculateEndDate(start);

                // Guarded on Pending -> zero rows affected means this activation already happened (idempotent, e.g. a re-verify race).
                var affected = await repository.GetManyQueryable(t => t.Id == requestDto.UserSubscriptionId && t.Status == UserSubscriptionStatus.Pending)
                    .ExecuteUpdateAsync(t => t
                        .SetProperty(p => p.Status, UserSubscriptionStatus.Active)
                        .SetProperty(p => p.StartDate, start)
                        .SetProperty(p => p.ExpirationDate, end)
                        .SetProperty(p => p.ExternalSubscriptionId, requestDto.ExternalSubscriptionId));
                if (affected == 0)
                {
                    return new(OperationResult.NotValid) { Data = false, Errors = [new() { Message = Localizer.Value["InvalidSubscriptionStatus"] },] };
                }

                await CreateQuotasAsync(uow, sub.SubscriptionPlanId, sub.BillingInterval, requestDto.UserSubscriptionId);

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// Snapshots one quota bucket per feature group from the plan's current SubscriptionPlanFeature rows, at
        /// the subscription's own <paramref name="billingInterval"/>, onto a (already Active) UserSubscription -
        /// first deleting any quota rows it already has. The delete is a no-op for
        /// ActivateSubscriptionAsync/GrantSubscriptionAsync (a brand-new subscription never has prior quota
        /// rows); it's required for ApplyPlanSwitchAsync, which reuses this same helper on an existing
        /// subscription switching plans - without it, old and new plan sharing a FeatureId would violate
        /// UserSubscriptionQuotaFeature's (UserSubscriptionId, FeatureId) unique index. Cascades to
        /// UserSubscriptionQuotaFeature automatically (DeleteBehavior.Cascade on that FK). Saves its own changes.
        /// </summary>
        /// <param name="uow">The caller's already-open unit of work - never disposed here.</param>
        /// <param name="subscriptionPlanId">The plan whose current SubscriptionPlanFeature rows to snapshot.</param>
        /// <param name="billingInterval">Which of the plan's per-interval limits to snapshot.</param>
        /// <param name="userSubscriptionId">The (already Active) subscription to snapshot quota onto.</param>
        /// <param name="preserveUsage">
        /// When <see langword="true"/> (an immediate mid-cycle plan switch only - see ApplyPlanSwitchAsync), each
        /// new bucket's <c>Used</c> is carried forward from whichever old bucket(s) covered any of the same
        /// FeatureIds, instead of starting at 0 - an immediate switch only bills the prorated difference for the
        /// rest of the *current* period, not a fresh period, so consumption already made this period must not be
        /// wiped just because the plan changed underneath it. Carried usage is capped to the new bucket's own
        /// Limit (never negative Remaining) and takes the max across old buckets that fed into it, since a single
        /// old Used value can legitimately apply to more than one FeatureId when pooled. <see langword="false"/>
        /// (the default) keeps every other caller's original always-starts-at-0 behavior: a brand-new
        /// subscription (ActivateSubscriptionAsync/GrantSubscriptionAsync) has no prior usage to preserve, and a
        /// deferred switch applied at a real renewal boundary (RenewSubscriptionAsync) is a genuine new period.
        /// </param>
        private static async Task CreateQuotasAsync(IUnitOfWork uow, long subscriptionPlanId, BillingInterval billingInterval, long userSubscriptionId, bool preserveUsage = false)
        {
            var oldUsedByFeatureId = preserveUsage
                ? (await uow.GetRepository<UserSubscriptionQuota>()
                    .GetManyQueryable(t => t.UserSubscriptionId == userSubscriptionId)
                    .Select(t => new { t.Used, FeatureIds = t.Features.Select(f => f.FeatureId) })
                    .ToListAsync())
                    .SelectMany(t => t.FeatureIds.Select(featureId => (featureId, t.Used)))
                    .ToLookup(t => t.featureId, t => t.Used)
                : null;

            _ = await uow.GetRepository<UserSubscriptionQuota>()
                .GetManyQueryable(t => t.UserSubscriptionId == userSubscriptionId)
                .ExecuteDeleteAsync();

            var planFeatures = await uow.GetRepository<SubscriptionPlanFeature>()
                .GetManyQueryable(t => t.SubscriptionPlanId == subscriptionPlanId && t.BillingInterval == billingInterval && t.Feature!.IsActive)
                .Select(t => new { t.FeatureId, t.Limit, t.FeatureGroupKey, t.FeatureGroupDescription, FeatureDescription = t.Feature!.Description })
                .ToListAsync();

            var quotaRepository = uow.GetRepository<UserSubscriptionQuota>();
            var quotaFeatureRepository = uow.GetRepository<UserSubscriptionQuotaFeature>();

            // One quota bucket per group; a null FeatureGroupKey is its own singleton group (unpooled feature).
            foreach (var group in planFeatures.GroupBy(pf => pf.FeatureGroupKey ?? $"single:{pf.FeatureId}"))
            {
                var first = group.First();
                var carriedUsed = oldUsedByFeatureId is null
                    ? 0
                    : group.SelectMany(pf => oldUsedByFeatureId[pf.FeatureId]).DefaultIfEmpty(0).Max();
                var quota = new UserSubscriptionQuota
                {
                    UserSubscriptionId = userSubscriptionId,
                    Limit = first.Limit,
                    Used = first.Limit is null ? carriedUsed : Math.Min(carriedUsed, first.Limit.Value),
                    // Resolved once here: the pool's description when pooled, else this feature's own.
                    Description = first.FeatureGroupDescription ?? first.FeatureDescription,
                };
                quotaRepository.Add(quota);

                foreach (var planFeature in group)
                {
                    quotaFeatureRepository.Add(new UserSubscriptionQuotaFeature
                    {
                        UserSubscriptionQuota = quota,
                        UserSubscriptionId = userSubscriptionId,
                        FeatureId = planFeature.FeatureId,
                    });
                }
            }
            _ = await uow.SaveChangesAsync();
        }

        public async Task<ResultData<bool>> RenewSubscriptionAsync(long userSubscriptionId, DateTimeOffset? gatewayPeriodEnd = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<UserSubscription>();

                var sub = await repository.GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .Select(t => new { t.BillingInterval, t.ExpirationDate, t.PendingSwitchSubscriptionPlanId, t.PendingSwitchPricePaid, t.PendingSwitchBillingInterval })
                    .FirstOrDefaultAsync();
                if (sub is null)
                {
                    // Not Active (already Expired/Cancelled, or the id doesn't exist) - a safe no-op, same
                    // "nothing left to do" idempotency style as ActivateSubscriptionAsync's zero-rows-affected case.
                    return new(OperationResult.Succeeded) { Data = false };
                }

                // Prefer the gateway's own reported period end (threaded through from the invoice.paid webhook
                // - see RecurringWebhookEventDto.PeriodEnd) over a locally recomputed one: BillingInterval.
                // CalculateEndDate uses a fixed day-count per interval (Monthly=30, Quarterly=90, Annual=365),
                // which drifts from Stripe's own real calendar-month/year billing by 1-3 days depending on which
                // months are spanned (any 31-day month, a leap year, ...) - live-reported as a mismatch between
                // Stripe's own next-invoice date and this app's ExpirationDate. Falls back to the old
                // calculation only if the gateway genuinely didn't report one (shouldn't happen for a real
                // subscription_cycle invoice - see the DTO's own doc comment).
                var newExpirationDate = gatewayPeriodEnd ?? sub.BillingInterval.CalculateEndDate(sub.ExpirationDate ?? DateTimeOffset.UtcNow);

                // Any successful renewal - whether the very next charge after a failure, or an unrelated later
                // one - clears LastPaymentFailedDate in both branches below: a prior invoice.payment_failed
                // stopped mattering the moment a charge actually went through.

                // A pending downgrade (POST subscriptions/me/switch to a cheaper plan and/or a smaller billing
                // interval) applies here, at the renewal boundary, instead of the usual same-plan extension -
                // the gateway's own Subscription Schedule already flipped the price at this same boundary, so
                // local state just needs to catch up.
                if (sub.PendingSwitchSubscriptionPlanId.HasValue && sub.PendingSwitchPricePaid.HasValue)
                {
                    // Falls back to the subscription's current interval when null - only ever happens for a
                    // plan-only pending switch recorded before PendingSwitchBillingInterval existed, or one
                    // that never touched interval, so "keep the current interval" is exactly correct either way.
                    var newBillingInterval = sub.PendingSwitchBillingInterval ?? sub.BillingInterval;
                    // The gateway's own reported period end (if any) is authoritative regardless of which
                    // interval applies - Stripe already billed for this exact boundary, a plan/interval switch
                    // doesn't change when that boundary falls. Only recompute locally (interval-aware, since the
                    // period Stripe's schedule just started at this same boundary runs on the *new* interval,
                    // not the one that just ended) when the gateway didn't report one.
                    var switchExpirationDate = gatewayPeriodEnd ?? newBillingInterval.CalculateEndDate(sub.ExpirationDate ?? DateTimeOffset.UtcNow);

                    var switchAffected = await repository.GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                        .ExecuteUpdateAsync(t => t
                            .SetProperty(p => p.SubscriptionPlanId, sub.PendingSwitchSubscriptionPlanId.Value)
                            .SetProperty(p => p.PricePaid, sub.PendingSwitchPricePaid.Value)
                            .SetProperty(p => p.BillingInterval, newBillingInterval)
                            .SetProperty(p => p.ExpirationDate, switchExpirationDate)
                            .SetProperty(p => p.PendingSwitchSubscriptionPlanId, (long?)null)
                            .SetProperty(p => p.PendingSwitchPricePaid, (decimal?)null)
                            .SetProperty(p => p.PendingSwitchBillingInterval, (BillingInterval?)null)
                            .SetProperty(p => p.LastPaymentFailedDate, (DateTimeOffset?)null));
                    if (switchAffected == 0)
                    {
                        // Lost a race - nothing to renew.
                        return new(OperationResult.Succeeded) { Data = false };
                    }

                    await CreateQuotasAsync(uow, sub.PendingSwitchSubscriptionPlanId.Value, newBillingInterval, userSubscriptionId);
                    return new(OperationResult.Succeeded) { Data = true };
                }

                var affected = await repository.GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t
                        .SetProperty(p => p.ExpirationDate, newExpirationDate)
                        .SetProperty(p => p.LastPaymentFailedDate, (DateTimeOffset?)null));
                if (affected == 0)
                {
                    // Lost a race (e.g. cancelled between the read above and this update) - nothing to renew.
                    return new(OperationResult.Succeeded) { Data = false };
                }

                _ = await uow.GetRepository<UserSubscriptionQuota>()
                    .GetManyQueryable(t => t.UserSubscriptionId == userSubscriptionId)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.Used, 0));

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> CancelSubscriptionAsync(long userSubscriptionId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var affected = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.Status, UserSubscriptionStatus.Cancelled));

                return new(OperationResult.Succeeded) { Data = affected > 0 };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> RequestCancellationAsync(long userSubscriptionId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                // A pending downgrade doesn't make sense once cancellation is requested - the subscription is
                // ending anyway, so clear it rather than leaving it to (incorrectly) apply at a renewal that will
                // never happen. The gateway-side schedule attached by the switch is released separately, by
                // IRecurringPaymentGatewayProvider.CancelSubscriptionAsync, before this is called.
                var affected = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t
                        .SetProperty(p => p.CancelAtPeriodEnd, true)
                        .SetProperty(p => p.PendingSwitchSubscriptionPlanId, (long?)null)
                        .SetProperty(p => p.PendingSwitchPricePaid, (decimal?)null)
                        .SetProperty(p => p.PendingSwitchBillingInterval, (BillingInterval?)null));

                return new(OperationResult.Succeeded) { Data = affected > 0 };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> ResumeSubscriptionAsync(long userSubscriptionId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var affected = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.CancelAtPeriodEnd, false));

                return new(OperationResult.Succeeded) { Data = affected > 0 };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>One (plan, billing interval) row of the complete upgrade-suggestion matrix built in
        /// <see cref="ConsumeQuotaAsync"/> - every plan+interval offering the failed feature, unfiltered, so the
        /// frontend gets a fixed, stable grid and uses <see cref="CanUpgrade"/> (not an entry's absence) to
        /// decide what's selectable.</summary>
        private sealed record UpgradeCandidate(long SubscriptionPlanId, string? PlanTitle, int? Limit, BillingInterval BillingInterval, bool IsCurrent, bool CanUpgrade);

        public async Task<ResultData<ConsumeQuotaResponseDto>> ConsumeQuotaAsync([NotNull] ConsumeQuotaRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var quotaRepository = uow.GetRepository<UserSubscriptionQuota>();
                var now = DateTimeOffset.UtcNow;

                for (var attempt = 0; attempt < 2; attempt++)
                {
                    var candidate = await quotaRepository.GetManyQueryable(q =>
                            q.Features.Any(f => f.Feature!.Code == requestDto.FeatureCode)
                            && q.UserSubscription!.UserId == requestDto.UserId
                            && q.UserSubscription.Status == UserSubscriptionStatus.Active
                            && q.UserSubscription.ExpirationDate > now
                            && (q.Limit == null || q.Used + requestDto.Amount <= q.Limit))
                        .OrderBy(q => q.UserSubscription!.ExpirationDate)
                        .Select(q => new
                        {
                            q.Id,
                            q.Limit,
                            q.Used,
                            q.UserSubscriptionId,
                            // The specific feature this event is for, even when the bucket pools several -
                            // Used above is the pooled total, but the log needs to attribute this event correctly.
                            q.Features.First(f => f.Feature!.Code == requestDto.FeatureCode).FeatureId,
                        })
                        .FirstOrDefaultAsync();

                    if (candidate is null)
                    {
                        break;
                    }

                    // Guard re-checked in the WHERE clause: safe under concurrent consumption of the same row.
                    var affected = await quotaRepository.GetManyQueryable(q => q.Id == candidate.Id && (q.Limit == null || q.Used + requestDto.Amount <= q.Limit))
                        .ExecuteUpdateAsync(t => t.SetProperty(p => p.Used, p => p.Used + requestDto.Amount));
                    if (affected == 1)
                    {
                        // Best-effort, deliberately isolated from the method's own try/catch: the decrement
                        // above already committed directly (ExecuteUpdateAsync, not part of a SaveChanges unit
                        // of work) and is the source of truth for enforcement - a failure writing the log entry
                        // must never turn a successful consumption into a reported failure (the caller would
                        // wrongly fall back to charging wallet points on top of an already-spent quota unit),
                        // only this one event's reporting trail would be missing.
                        try
                        {
                            uow.GetRepository<SubscriptionQuotaConsumptionLog>().Add(new()
                            {
                                UserId = requestDto.UserId,
                                UserSubscriptionId = candidate.UserSubscriptionId,
                                FeatureId = candidate.FeatureId,
                                Amount = requestDto.Amount,
                                IdentifierId = requestDto.IdentifierId,
                                CreationDate = now,
                            });
                            _ = await uow.SaveChangesAsync();
                        }
                        catch (Exception logExc)
                        {
                            Logger.Value.LogException(logExc);
                        }

                        return new(OperationResult.Succeeded)
                        {
                            // CurrentSubscriptionId doubles as "which subscription just paid for this" on a
                            // successful consumption (see its doc comment) - callers that need to reverse this
                            // exact consumption later (ContentDeliveryService, when the content it just paid for
                            // fails to actually deliver) need it to call RefundQuotaAsync against the right bucket.
                            Data = new() { Consumed = true, RemainingQuota = candidate.Limit - candidate.Used - requestDto.Amount, CurrentSubscriptionId = candidate.UserSubscriptionId },
                        };
                    }
                    // Lost a race against a concurrent consumer; retry once against a fresh read.
                }

                return await RefusalAsync(uow, requestDto, now);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<ConsumeQuotaResponseDto>> GetRefusalAsync(long userId, [NotNull] string featureCode)
        {
            try
            {
                return await RefusalAsync(UnitOfWorkProvider.Value.CreateUnitOfWork(), new() { UserId = userId, FeatureCode = featureCode }, DateTimeOffset.UtcNow);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>What a refused charge answers: why (no subscription, feature not in the plan, quota used up), the current
        /// plan, and every plan and interval that offers the feature, with prices. Charges nothing.</summary>
        private async Task<ResultData<ConsumeQuotaResponseDto>> RefusalAsync(IUnitOfWork uow, ConsumeQuotaRequestDto requestDto, DateTimeOffset now)
        {
            var quotaRepository = uow.GetRepository<UserSubscriptionQuota>();
            // Earliest-expiring, same tie-break ConsumeQuotaAsync's own candidate query above uses - a user
            // can have more than one Active subscription (stacking is permitted, never blocked at purchase
            // time), so this is "a" representative current subscription, not necessarily the only one. Good
            // enough for the client to know "I already have something active, route this as a switch, not a
            // fresh purchase" - see docs/business/subscriptions.md, "Quota consumption and the points
            // fallback" and the CurrentSubscriptionId doc comment on ConsumeQuotaResponseDto.
            var activeSubscription = await uow.GetRepository<UserSubscription>()
                .GetManyQueryable(s => s.UserId == requestDto.UserId && s.Status == UserSubscriptionStatus.Active && s.ExpirationDate > now)
                .OrderBy(s => s.ExpirationDate)
                .Select(s => new { s.Id, s.SubscriptionPlanId, PlanTitle = s.SubscriptionPlan!.Title, s.BillingInterval })
                .FirstOrDefaultAsync();

            QuotaFailureReason reason;
            int? currentLimit = 0;
            if (activeSubscription is null)
            {
                reason = QuotaFailureReason.NoActiveSubscription;
            }
            else
            {
                var existingQuota = await quotaRepository.GetManyQueryable(q =>
                        q.Features.Any(f => f.Feature!.Code == requestDto.FeatureCode)
                        && q.UserSubscription!.UserId == requestDto.UserId
                        && q.UserSubscription.Status == UserSubscriptionStatus.Active
                        && q.UserSubscription.ExpirationDate > now)
                    .Select(q => new { q.Limit })
                    .FirstOrDefaultAsync();

                if (existingQuota is null)
                {
                    reason = QuotaFailureReason.FeatureNotInPlan;
                }
                else
                {
                    reason = QuotaFailureReason.QuotaExhausted;
                    currentLimit = existingQuota.Limit;
                }
            }

            // The complete matrix, not a filtered/capped shortlist: every (plan, interval) pair that offers
            // this feature on an active plan, whether or not it would actually raise the caller's quota.
            // The frontend needs the full, stable set to render a fixed grid - CanUpgrade below (not
            // omission) is what tells it which cards are selectable versus greyed out. Matched to the
            // plan's default (global) price at the SAME billing interval - a SubscriptionPlanFeature row's
            // Limit only applies at its own BillingInterval, not fanned out across every interval the plan
            // is sold at (Monthly/Annual/... can legitimately have different limits).
            var allCandidates = await uow.GetRepository<SubscriptionPlanFeature>()
                .GetManyQueryable(pf => pf.Feature!.Code == requestDto.FeatureCode && pf.SubscriptionPlan!.IsActive)
                .SelectMany(pf => pf.SubscriptionPlan!.Prices.Where(pr => pr.CountryCode == null && pr.BillingInterval == pf.BillingInterval), (pf, pr) => new
                {
                    pf.SubscriptionPlanId,
                    PlanTitle = pf.SubscriptionPlan!.Title,
                    pf.Limit,
                    pr.BillingInterval,
                })
                .ToListAsync();

            // IsCurrent: this exact (plan, interval) is the one the caller is already on - not offered as a
            // target even if the live SubscriptionPlanFeature.Limit has since drifted above the caller's own
            // snapshotted currentLimit (an admin raising a plan's limit after activation shouldn't make
            // "switching" to the identical subscription a selectable action).
            // CanUpgrade: currentLimit == null means the caller's existing quota is already unlimited -
            // nothing is a better upgrade; pf.Limit == null (an unlimited plan feature) always beats a
            // finite currentLimit. Regrouped by plan below so a plan offered at several intervals appears
            // once, with all of its prices nested inside instead of repeating the plan's own fields per interval.
            var survivingCandidates = allCandidates
                .Select(c =>
                {
                    var isCurrent = activeSubscription is not null && c.SubscriptionPlanId == activeSubscription.SubscriptionPlanId
                        && c.BillingInterval == activeSubscription.BillingInterval;
                    return new UpgradeCandidate(c.SubscriptionPlanId, c.PlanTitle, c.Limit, c.BillingInterval, isCurrent,
                        CanUpgrade: !isCurrent && currentLimit != null && (c.Limit == null || c.Limit > currentLimit));
                })
                .ToList();

            // Fetched directly (not via ISubscriptionService) to avoid a circular dependency:
            // SubscriptionService -> PaymentService -> ISubscriptionQuotaService already exists,
            // so this service can't also depend on ISubscriptionService.
            var candidatePlanIds = survivingCandidates.Select(c => c.SubscriptionPlanId).Distinct();
            var suggestedPlans = survivingCandidates.Count == 0
                ? []
                : await uow.GetRepository<SubscriptionPlan>()
                    .GetManyQueryable(p => candidatePlanIds.Contains(p.Id))
                    .Select(p => new
                    {
                        p.Id,
                        p.Highlight,
                        Prices = p.Prices.Where(pr => pr.CountryCode == null)
                            .Select(pr => new { pr.BillingInterval, pr.Currency, pr.Price }).ToList(),
                    })
                    .ToListAsync();

            // Fetched separately (not nested in the plan projection above) and grouped in-memory - avoids
            // relying on EF Core to translate a nested GroupBy inside the plans' own Select.
            var featureRows = suggestedPlans.Count == 0
                ? []
                : await uow.GetRepository<SubscriptionPlanFeature>()
                    .GetManyQueryable(f => candidatePlanIds.Contains(f.SubscriptionPlanId))
                    .Select(f => new
                    {
                        f.SubscriptionPlanId,
                        f.FeatureId,
                        FeatureCode = f.Feature!.Code,
                        FeatureName = f.Feature.Name,
                        FeatureDescription = f.Feature.Description,
                        f.BillingInterval,
                        f.Limit,
                        f.FeatureGroupKey,
                        f.FeatureGroupDescription,
                    })
                    .ToListAsync();

            // Scoped to one billing interval - a plan's feature groups (and their limits) can now differ
            // between Monthly/Annual/etc, so this can't be resolved once per plan anymore, only once per
            // (plan, interval) pair.
            List<UpgradeSuggestionFeatureGroupDto> BuildFeatureGroups(long planId, BillingInterval? billingInterval) =>
                [.. featureRows.Where(f => f.SubscriptionPlanId == planId && f.BillingInterval == billingInterval)
                    .GroupBy(f => f.FeatureGroupKey ?? $"single:{f.FeatureId}")
                    .Select(g =>
                    {
                        var first = g.First();
                        return new UpgradeSuggestionFeatureGroupDto
                        {
                            Features = g.Select(f => new PlanFeatureDto { FeatureId = f.FeatureId, FeatureCode = f.FeatureCode, FeatureName = f.FeatureName }).ToList(),
                            Limit = first.Limit,
                            // Resolved once here: the pool's description when pooled, else this feature's own.
                            Description = first.FeatureGroupDescription ?? first.FeatureDescription,
                        };
                    })];

            // A live sale campaign's first-payment price, for a caller the purchase would discount (no Active
            // subscription): the same lookup the purchase makes, so the price shown is the price charged.
            var campaign = await campaignService.Value.GetCheckoutCampaignAsync(requestDto.UserId);

            var suggestions = survivingCandidates
                .GroupBy(c => c.SubscriptionPlanId)
                .Select(g =>
                {
                    var first = g.First();
                    var plan = suggestedPlans.FirstOrDefault(p => p.Id == first.SubscriptionPlanId);

                    var prices = g.Select(c =>
                    {
                        var price = plan?.Prices.FirstOrDefault(pr => pr.BillingInterval == c.BillingInterval);
                        var monthlyEquivalentPrice = price is null ? (decimal?)null : price.Price / (price.BillingInterval.Days / 30m);

                        // Discount is only meaningful relative to this same plan's own Monthly price (same
                        // SubscriptionPlanId, no title/tier guessing) - never shown for the Monthly entry itself
                        // or when the plan has no Monthly price to compare against.
                        decimal? discountPercent = null;
                        if (price is not null && c.BillingInterval != BillingInterval.Monthly)
                        {
                            var monthlyPrice = plan?.Prices.FirstOrDefault(pr => pr.BillingInterval == BillingInterval.Monthly);
                            if (monthlyPrice is not null && monthlyPrice.Price > 0)
                            {
                                discountPercent = Math.Round((1 - (monthlyEquivalentPrice!.Value / monthlyPrice.Price)) * 100, 2);
                            }
                        }

                        // Resolved per interval - this plan's feature groups (and their limits) can differ
                        // between Monthly/Annual/etc, so "what you'd get" is computed once per (plan, interval).
                        var featureGroups = BuildFeatureGroups(first.SubscriptionPlanId, c.BillingInterval);

                        // The interval's own feature groups already resolved pooling; reuse the group covering
                        // the specific feature the caller was blocked on, so "why you're blocked" and "what
                        // you'd get" agree without a second lookup on the client.
                        var failedGroup = featureGroups.FirstOrDefault(gr => gr.Features.Any(f => f.FeatureCode == requestDto.FeatureCode));

                        return new UpgradeSuggestionPriceDto
                        {
                            BillingInterval = c.BillingInterval,
                            Currency = price?.Currency,
                            CurrencySymbol = price?.Currency.Symbol,
                            Price = price?.Price,
                            MonthlyEquivalentPrice = monthlyEquivalentPrice,
                            DiscountPercent = discountPercent,
                            CampaignPrice = price is null || campaign is null ? null : CheckoutRecoveryPricing.DiscountedPrice(price.Price, campaign.DiscountPercent),
                            Limit = c.Limit,
                            IsCurrent = c.IsCurrent,
                            CanUpgrade = c.CanUpgrade,
                            PooledFeatureCodes = failedGroup?.Features.Count() > 1
                                ? failedGroup.Features.Where(f => f.FeatureCode != requestDto.FeatureCode).Select(f => f.FeatureCode!).ToList()
                                : null,
                            Description = failedGroup?.Description,
                            FeatureGroups = featureGroups,
                        };
                    }).ToList();

                    return new UpgradeSuggestionDto
                    {
                        Id = first.SubscriptionPlanId,
                        Title = first.PlanTitle,
                        Highlight = plan?.Highlight ?? false,
                        Prices = prices,
                    };
                })
                .ToList();

            // Ready-made tab/period manifest: distinct intervals present anywhere above, in interval order,
            // so the caller doesn't have to scan every suggested plan's prices to know which periods exist.
            var availableBillingIntervals = suggestions
                .SelectMany(s => s.Prices ?? [])
                .Select(p => p.BillingInterval)
                .Where(bi => bi is not null)
                .Distinct()
                .OrderBy(bi => bi!.Value)
                .Select(bi => bi!.Name)
                .ToList();

            return new(OperationResult.Succeeded)
            {
                Data = new()
                {
                    Consumed = false,
                    Reason = reason,
                    CurrentSubscriptionId = activeSubscription?.Id,
                    CurrentPlanId = activeSubscription?.SubscriptionPlanId,
                    CurrentPlanTitle = activeSubscription?.PlanTitle,
                    UpgradeSuggestions = suggestions,
                    AvailableBillingIntervals = availableBillingIntervals,
                },
            };
        }

        public async Task<ResultData<int>> RefundQuotaAsync([NotNull] RefundQuotaRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var quotaRepository = uow.GetRepository<UserSubscriptionQuota>();
                var logRepository = uow.GetRepository<SubscriptionQuotaConsumptionLog>();

                var candidate = await quotaRepository.GetManyQueryable(q =>
                        q.UserSubscriptionId == requestDto.UserSubscriptionId && q.Features.Any(f => f.Feature!.Code == requestDto.FeatureCode))
                    .Select(q => new { q.Id, q.Used, q.Features.First(f => f.Feature!.Code == requestDto.FeatureCode).FeatureId })
                    .FirstOrDefaultAsync();
                if (candidate is null)
                {
                    // The bucket this consumption came from no longer exists (e.g. a plan switch or renewal
                    // already re-snapshotted it since the original charge) - nothing left to credit back. Not an
                    // error: the caller (ContentDeliveryService) still needs its own undelivered-download failure
                    // to win, this method just couldn't undo the charge too.
                    return new(OperationResult.Succeeded) { Data = 0 };
                }

                // Never refunds more than what's actually sitting in Used right now - a bucket reset by a renewal
                // since the charge would otherwise go negative.
                var refundAmount = Math.Min(requestDto.Amount, candidate.Used);
                if (refundAmount <= 0)
                {
                    return new(OperationResult.Succeeded) { Data = 0 };
                }

                // The automatic refund (download failed after the charge) never learns its charge's log id, so it
                // links the latest still-unrefunded charge for the same bucket, feature and content item. Null when
                // there is none (that charge's own best-effort log write failed): the refund is then unlinked.
                var refundOfLogId = requestDto.RefundOfLogId ?? await logRepository.GetManyQueryable(t =>
                        t.UserSubscriptionId == requestDto.UserSubscriptionId
                        && t.FeatureId == candidate.FeatureId
                        && t.IdentifierId == requestDto.IdentifierId
                        && t.Amount > 0
                        && t.RefundLog == null)
                    .OrderByDescending(t => t.Id)
                    .Select(t => (long?)t.Id)
                    .FirstOrDefaultAsync();

                // The refund row and the credit commit together. The row goes first: its unique RefundOfLogId is
                // what stops a second refund of the same charge (a double-click, a retry), and it has to fail before
                // anything is credited. If the credit then affects no row, disposing the scope rolls the row back.
                using (var trn = uow.CreateTransactionScope())
                {
                    logRepository.Add(new()
                    {
                        UserId = requestDto.UserId,
                        UserSubscriptionId = requestDto.UserSubscriptionId,
                        FeatureId = candidate.FeatureId,
                        // Negative, so usage reporting (SUM(Amount)) nets the refunded charge out.
                        Amount = -refundAmount,
                        IdentifierId = requestDto.IdentifierId,
                        RefundOfLogId = refundOfLogId,
                        RefundedByUserId = requestDto.RefundedByUserId,
                        CreationDate = DateTimeOffset.UtcNow,
                    });
                    _ = await uow.SaveChangesAsync();

                    var affected = await quotaRepository.GetManyQueryable(q => q.Id == candidate.Id && q.Used >= refundAmount)
                        .ExecuteUpdateAsync(t => t.SetProperty(p => p.Used, p => p.Used - refundAmount));
                    if (affected != 1)
                    {
                        return new(OperationResult.Succeeded) { Data = 0 };
                    }

                    trn.Complete();
                }

                return new(OperationResult.Succeeded) { Data = refundAmount };
            }
            catch (UniqueConstraintException)
            {
                return new(OperationResult.NotValid) { Data = 0, Errors = [new() { Message = Localizer.Value["UsageEventAlreadyRefunded"] },] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = 0, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<UserSubscriptionDto>> GetCurrentSubscriptionAsync(long userId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var subscription = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.UserId == userId && t.Status == UserSubscriptionStatus.Active)
                    .OrderByDescending(t => t.ExpirationDate)
                    .Select(t => new
                    {
                        t.Id,
                        t.SubscriptionPlanId,
                        PlanTitle = t.SubscriptionPlan!.Title,
                        t.Status,
                        t.StartDate,
                        t.ExpirationDate,
                        t.PricePaid,
                        t.Currency,
                        t.BillingInterval,
                        // Fixed 2026-09-14, live-reported: a cancelled-but-not-yet-expired subscription (still
                        // Active, quota still usable, per CancelAtPeriodEnd's own doc comment) kept reporting
                        // AutoRenews=true, since this used to be purely "is this gateway-backed at all" -
                        // predating CancelAtPeriodEnd and never revisited when that feature was added. A
                        // subscription scheduled to end at period end is exactly the "won't auto-renew" case.
                        AutoRenews = t.ExternalSubscriptionId != null && !t.CancelAtPeriodEnd,
                        t.CancelAtPeriodEnd,
                        PendingSwitchPlanId = t.PendingSwitchSubscriptionPlanId,
                        PendingSwitchPlanTitle = t.PendingSwitchSubscriptionPlan!.Title,
                        t.PendingSwitchBillingInterval,
                        t.LastPaymentFailedDate,
                        Quotas = t.Quotas.Select(q => new
                        {
                            q.Limit,
                            q.Used,
                            q.Description,
                            Features = q.Features.Select(f => new { f.FeatureId, FeatureCode = f.Feature!.Code, FeatureName = f.Feature.Name }).ToList(),
                        }).ToList(),
                    })
                    .FirstOrDefaultAsync();

                if (subscription is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                // The plan's own live per-interval limits, alongside the subscriber's own snapshotted one - so a
                // client can show what the SAME plan grants at a different interval without a second round trip.
                // Fetched separately (not nested in the query above) and matched in-memory, same pattern as
                // SubscriptionService.AttachFeatureGroupsAsync - avoids relying on EF Core to translate a nested
                // GroupBy inside the subscription's own Select.
                var planFeatureRows = await uow.GetRepository<SubscriptionPlanFeature>()
                    .GetManyQueryable(pf => pf.SubscriptionPlanId == subscription.SubscriptionPlanId)
                    .Select(pf => new { pf.FeatureId, pf.BillingInterval, pf.Limit })
                    .ToListAsync();

                var dto = new UserSubscriptionDto
                {
                    Id = subscription.Id,
                    SubscriptionPlanId = subscription.SubscriptionPlanId,
                    PlanTitle = subscription.PlanTitle,
                    Status = subscription.Status,
                    StartDate = subscription.StartDate,
                    ExpirationDate = subscription.ExpirationDate,
                    PricePaid = subscription.PricePaid,
                    Currency = subscription.Currency,
                    BillingInterval = subscription.BillingInterval,
                    AutoRenews = subscription.AutoRenews,
                    CancelAtPeriodEnd = subscription.CancelAtPeriodEnd,
                    PendingSwitchPlanId = subscription.PendingSwitchPlanId,
                    PendingSwitchPlanTitle = subscription.PendingSwitchPlanTitle,
                    PendingSwitchBillingInterval = subscription.PendingSwitchBillingInterval,
                    LastPaymentFailedDate = subscription.LastPaymentFailedDate,
                    FeatureGroups = subscription.Quotas.Select(q => new UserSubscriptionQuotaDto
                    {
                        // Same resolved value as the bucket's own Description below - every feature in a
                        // pooled bucket shares it, matching the upgrade-suggestion feature-list shape.
                        Features = q.Features.Select(f => new UserSubscriptionQuotaFeatureDto
                        {
                            FeatureCode = f.FeatureCode,
                            FeatureName = f.FeatureName,
                            Description = q.Description,
                        }).ToList(),
                        Limit = q.Limit,
                        Used = q.Used,
                        Remaining = q.Limit - q.Used,
                        Description = q.Description,
                        // Matched by FeatureId, not the (possibly stale) FeatureGroupKey this bucket was
                        // snapshotted with - reflects the plan's current configuration, not the one at activation.
                        PlanLimits = planFeatureRows.Where(pf => q.Features.Any(f => f.FeatureId == pf.FeatureId))
                            .GroupBy(pf => pf.BillingInterval)
                            .Select(g => new PlanFeatureLimitDto { BillingInterval = g.Key, Limit = g.First().Limit })
                            .ToList(),
                    }).ToList(),
                };

                return new(OperationResult.Succeeded) { Data = dto };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// How overdue a subscription must be, past its own <c>ExpirationDate</c>, before
        /// <see cref="ExpireOverdueSubscriptionsAsync"/> will even consider it - confirmed live (2026-09-03), a
        /// perfectly healthy Daily recurring subscription's renewal webhook arrived ~1 hour after the naive
        /// per-interval expectation, every single cycle (the gateway's own real billing anchor simply differs
        /// slightly from what activation assumed) - ordinary jitter like that must never come anywhere near
        /// being mistaken for a genuinely lapsed subscription. Also referenced by
        /// <c>SubscriptionService.ResyncUserSubscriptionAsync</c>'s own doc comment as the threshold this job
        /// uses, for context - that action can be called manually at any time regardless of this constant, it
        /// isn't gated by it.
        /// </summary>
        internal static readonly TimeSpan OverdueGracePeriod = TimeSpan.FromHours(6);

        public async Task<ResultData<int>> ExpireOverdueSubscriptionsAsync()
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var now = DateTimeOffset.UtcNow;
                var graceThreshold = now - OverdueGracePeriod;

                var overdue = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Status == UserSubscriptionStatus.Active && t.ExpirationDate < graceThreshold)
                    .Select(t => new { t.Id, t.ExternalSubscriptionId, Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault() })
                    .ToListAsync();

                if (overdue.Count == 0)
                {
                    return new(OperationResult.Succeeded) { Data = 0 };
                }

                var idsToExpire = new List<long>();
                foreach (var item in overdue)
                {
                    if (item.ExternalSubscriptionId is null || item.Gateway is null)
                    {
                        // Not gateway-backed (a one-time/GamaTrain subscription) - nothing to reconcile against,
                        // same unconditional expiry as before this fix.
                        idsToExpire.Add(item.Id);
                        continue;
                    }

                    var provider = recurringGatewayFactory.Value.GetProvider(item.Gateway);
                    if (provider is null)
                    {
                        // No provider registered for this gateway - can't confirm either way. Leave Active
                        // rather than guess; same conservative choice as a failed status check below.
                        continue;
                    }

                    try
                    {
                        var status = await provider.GetSubscriptionStatusAsync(item.ExternalSubscriptionId);
                        if (status.OperationResult is not OperationResult.Succeeded || status.Data is null)
                        {
                            // Couldn't confirm (network error, gateway downtime, ...) - leave Active for the next
                            // run rather than expire on an unconfirmed guess. A stuck-Active row for one more day
                            // is a far smaller problem than wrongly cancelling a paying customer's subscription.
                            Logger.Value.LogWarning("ExpireOverdueSubscriptionsAsync: could not confirm gateway status for UserSubscriptionId {UserSubscriptionId} - leaving Active", item.Id);
                            continue;
                        }

                        if (status.Data.IsActive && status.Data.CurrentPeriodEnd is { } periodEnd && periodEnd > now)
                        {
                            // The gateway confirms this is actually still healthy - the local ExpirationDate
                            // only fell behind because a renewal webhook was missed or delayed. Self-heal rather
                            // than expire: syncs all the way to the gateway's real period end in one call, even
                            // if more than one cycle was missed, and never touches the gateway itself.
                            _ = await SyncExpirationFromGatewayAsync(item.Id, periodEnd, status.Data.LatestInvoiceId, status.Data.LatestInvoiceIsRenewal, status.Data.LatestInvoiceIsPaid, status.Data.LatestInvoiceAmountPaid);
                            continue;
                        }

                        // The gateway agrees this is genuinely over (canceled/unpaid/past_due/...) - stop it
                        // from continuing to auto-charge before flipping local state. Best-effort: a failure here
                        // must never block the local expiry below, same as before this fix.
                        _ = await provider.TerminateSubscriptionAsync(item.ExternalSubscriptionId);
                    }
                    catch (Exception exc)
                    {
                        Logger.Value.LogException(exc);
                        // Same conservative choice as an unsuccessful status check above - don't expire on an
                        // exception, leave it for the next run.
                        continue;
                    }

                    idsToExpire.Add(item.Id);
                }

                var affected = idsToExpire.Count == 0
                    ? 0
                    : await uow.GetRepository<UserSubscription>()
                        .GetManyQueryable(t => idsToExpire.Contains(t.Id) && t.Status == UserSubscriptionStatus.Active)
                        .ExecuteUpdateAsync(t => t.SetProperty(p => p.Status, UserSubscriptionStatus.Expired));

                return new(OperationResult.Succeeded) { Data = affected };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> SyncExpirationFromGatewayAsync(long userSubscriptionId, DateTimeOffset gatewayCurrentPeriodEnd, string? externalInvoiceId, bool invoiceIsRenewal = false, bool invoiceIsPaid = false, decimal? invoiceAmountPaid = null)
        {
            try
            {
                // Fixed 2026-10-05 (live, production): Stripe reports a subscription "active" with its new period's
                // end as soon as the renewal invoice is finalized, before the charge collects. A payment Stripe was still
                // confirming ("funds not confirmed yet", up to 4 business days) was pending when the nightly job ran, and this method recorded a $0 Paid
                // "Renewal", moved ExpirationDate a month ahead and reset quota - a free month if the charge then
                // fails, and if it succeeds the real invoice.paid webhook collides with that row and is skipped, so
                // the $39 is never recorded. Until the invoice is paid there is nothing to sync; leave the row as it
                // is and let the webhook renew it (or the gateway report past_due, and the job expire it).
                if (!invoiceIsPaid)
                {
                    return new(OperationResult.Succeeded) { Data = false };
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();

                var sub = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .Select(t => new { t.UserId, t.PricePaid, t.Currency, t.ExpirationDate, Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault() })
                    .FirstOrDefaultAsync();
                if (sub is null)
                {
                    return new(OperationResult.Succeeded) { Data = false };
                }

                // Fixed 2026-09-14, live-reported ("quota resets without extending expiration date"): the
                // gateway's own CurrentPeriodEnd can legitimately equal - not exceed - what's already stored,
                // e.g. an admin running this via ResyncUserSubscriptionAsync mid-period, well before the
                // gateway has actually rolled to a new cycle (its own LatestInvoiceId at that point just
                // points at the *current*, still-in-progress period's invoice, not a new one). Previously this
                // method reset quota unconditionally whenever the subscription was Active, regardless of
                // whether gatewayCurrentPeriodEnd was actually later than the existing ExpirationDate - so a
                // mid-period resync silently wiped a user's used quota for free, with no real renewal having
                // happened, and (below) could insert a duplicate-looking Payment row for a period already
                // recorded under a different id (e.g. the original Checkout Session id, not this invoice id).
                // A genuine no-op sync now does nothing at all - no Payment row, no ExpirationDate touch, no
                // quota reset - reported back as Synced=false, same as the "gateway doesn't confirm a healthy
                // period" case ResyncUserSubscriptionAsync already reports that way for.
                if (gatewayCurrentPeriodEnd <= (sub.ExpirationDate ?? DateTimeOffset.MinValue))
                {
                    return new(OperationResult.Succeeded) { Data = false };
                }

                if (externalInvoiceId is not null && sub.Gateway is not null && invoiceIsRenewal)
                {
                    // Records the recovered cycle's Payment ourselves, keyed by the gateway's own invoice id -
                    // the same (TransactionId, Gateway) idempotency guard PaymentService.HandleInvoicePaidAsync
                    // already relies on everywhere else. This is what makes this whole method safe against the
                    // "missing" webhook actually arriving for real later (a delayed retry): its own insert
                    // attempt for the same invoice collides here, so it correctly skips renewing/resetting quota
                    // a second time - without this, a late-arriving retry after we've already self-healed would
                    // double-extend ExpirationDate and wipe out quota usage made in between.
                    //
                    // The first invoice skips this insert too (fixed 2026-09-15, live-reported; now covered by invoiceIsRenewal): a
                    // subscription still on its first ("subscription_create") period - most commonly one
                    // cancelling at period end, which never reaches a second invoice - can have ExpirationDate
                    // legitimately drift stale (the calendar-drift bug fixed above) without any webhook ever
                    // having gone missing. That first invoice's charge was already recorded under the Checkout
                    // Session id by the original purchase flow, so recording it again here - under the invoice
                    // id instead - doesn't collide with anything (different TransactionId) and silently inserts
                    // a second, phantom Payment for a charge Stripe never actually made that day. The
                    // ExpirationDate correction and quota reset below are still correct and wanted either way -
                    // only this Payment insert needs gating.
                    //
                    // Fixed 2026-09-28 (live, production): that gate used to exclude only the first invoice, so a
                    // latest invoice that was an immediate plan switch's proration ("subscription_update") was
                    // recorded here as a full-price Renewal - a real $89.88 upgrade charge showed up as a $199
                    // renewal. The gate is now positive (invoiceIsRenewal: only a genuine "subscription_cycle"
                    // invoice), and the amount is what the gateway says the invoice charged, not PricePaid.
                    try
                    {
                        uow.GetRepository<Payment>().Add(new()
                        {
                            UserId = sub.UserId,
                            Amount = invoiceAmountPaid ?? sub.PricePaid,
                            Currency = sub.Currency,
                            Status = PaymentStatus.Paid,
                            Gateway = sub.Gateway,
                            CreationDate = DateTimeOffset.UtcNow,
                            VerifyDate = DateTimeOffset.UtcNow,
                            TransactionId = externalInvoiceId,
                            UserSubscriptionId = userSubscriptionId,
                            // A missed webhook's cycle caught up by reconciliation is still, from the
                            // business's perspective, an ordinary renewal - same Kind as HandleInvoicePaidAsync.
                            Kind = PaymentKind.Renewal,
                        });
                        _ = await uow.SaveChangesAsync();
                    }
                    catch (UniqueConstraintException)
                    {
                        // Already recorded - either an earlier reconciliation run already caught this exact
                        // cycle up, or the "missing" webhook actually arrived and was processed normally in the
                        // meantime. Either way, syncing again would double-extend/double-reset - safe no-op.
                        return new(OperationResult.Succeeded) { Data = false };
                    }
                }

                var affected = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t
                        .SetProperty(p => p.ExpirationDate, gatewayCurrentPeriodEnd)
                        .SetProperty(p => p.LastPaymentFailedDate, (DateTimeOffset?)null));
                if (affected == 0)
                {
                    return new(OperationResult.Succeeded) { Data = false };
                }

                _ = await uow.GetRepository<UserSubscriptionQuota>()
                    .GetManyQueryable(t => t.UserSubscriptionId == userSubscriptionId)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.Used, 0));

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// Brings every Active subscription on a plan up to the plan's current features, additively. Quotas are snapshotted
        /// at activation (see CreateQuotasAsync) and renewal only resets Used, so a feature an admin adds to a plan later
        /// would otherwise never reach existing subscribers. For each subscription, at its own BillingInterval:
        /// a missing feature whose plan group the subscriber already has a bucket for is attached to that bucket (sharing
        /// its remaining balance; the bucket's description is refreshed to the group's current one), and a missing
        /// feature from a group with no bucket yet gets a new bucket at the plan's limit, starting at Used = 0.
        /// Never changes an existing Limit or Used and never removes a feature, so it can't take anything away from a
        /// paying subscriber, and running it again is a no-op.
        /// </summary>
        public async Task<ResultData<SyncPlanFeaturesResponseDto>> SyncPlanFeaturesAsync(long subscriptionPlanId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();

                var planExists = await uow.GetRepository<SubscriptionPlan>()
                    .GetManyQueryable(t => t.Id == subscriptionPlanId)
                    .AnyAsync();
                if (!planExists)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["SubscriptionPlanNotFound"] },] };
                }

                var planFeatures = await uow.GetRepository<SubscriptionPlanFeature>()
                    .GetManyQueryable(t => t.SubscriptionPlanId == subscriptionPlanId && t.Feature!.IsActive)
                    .Select(t => new { t.FeatureId, t.BillingInterval, t.Limit, t.FeatureGroupKey, t.FeatureGroupDescription, FeatureDescription = t.Feature!.Description })
                    .ToListAsync();

                var subscriptions = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.SubscriptionPlanId == subscriptionPlanId && t.Status == UserSubscriptionStatus.Active)
                    .Select(t => new
                    {
                        t.Id,
                        t.BillingInterval,
                        Quotas = t.Quotas.Select(q => new { q.Id, FeatureIds = q.Features.Select(f => f.FeatureId) }),
                    })
                    .ToListAsync();

                var quotaRepository = uow.GetRepository<UserSubscriptionQuota>();
                var quotaFeatureRepository = uow.GetRepository<UserSubscriptionQuotaFeature>();
                SyncPlanFeaturesResponseDto response = new();

                foreach (var subscription in subscriptions)
                {
                    var covered = subscription.Quotas.SelectMany(q => q.FeatureIds).ToHashSet();
                    var added = 0;

                    // Same grouping as CreateQuotasAsync: a null FeatureGroupKey is its own singleton group.
                    var groups = planFeatures.Where(pf => pf.BillingInterval == subscription.BillingInterval)
                        .GroupBy(pf => pf.FeatureGroupKey ?? $"single:{pf.FeatureId}");
                    foreach (var group in groups)
                    {
                        var missing = group.Where(pf => !covered.Contains(pf.FeatureId)).ToList();
                        if (missing.Count == 0)
                        {
                            continue;
                        }

                        var first = group.First();
                        var description = first.FeatureGroupDescription ?? first.FeatureDescription;
                        var groupFeatureIds = group.Select(pf => pf.FeatureId).ToHashSet();
                        var existingQuotaId = subscription.Quotas
                            .Where(q => q.FeatureIds.Any(groupFeatureIds.Contains))
                            .OrderBy(q => q.Id)
                            .Select(q => (long?)q.Id)
                            .FirstOrDefault();

                        UserSubscriptionQuota? newQuota = null;
                        if (existingQuotaId is long quotaId)
                        {
                            var quota = await quotaRepository.GetManyQueryable(t => t.Id == quotaId, tracking: true).FirstAsync();
                            quota.Description = description;
                        }
                        else
                        {
                            newQuota = new UserSubscriptionQuota
                            {
                                UserSubscriptionId = subscription.Id,
                                Limit = first.Limit,
                                Used = 0,
                                Description = description,
                            };
                            quotaRepository.Add(newQuota);
                            response.QuotaCount++;
                        }

                        foreach (var featureId in missing.Select(pf => pf.FeatureId))
                        {
                            UserSubscriptionQuotaFeature quotaFeature = new()
                            {
                                UserSubscriptionId = subscription.Id,
                                FeatureId = featureId,
                            };
                            if (newQuota is null)
                            {
                                quotaFeature.UserSubscriptionQuotaId = existingQuotaId!.Value;
                            }
                            else
                            {
                                quotaFeature.UserSubscriptionQuota = newQuota;
                            }

                            quotaFeatureRepository.Add(quotaFeature);
                            _ = covered.Add(featureId);
                            added++;
                        }
                    }

                    if (added > 0)
                    {
                        response.SubscriptionCount++;
                        response.FeatureCount += added;
                    }
                }

                if (response.FeatureCount > 0)
                {
                    _ = await uow.SaveChangesAsync();
                }

                return new(OperationResult.Succeeded) { Data = response };
            }
            catch (UniqueConstraintException exc)
            {
                // A subscription gained one of these features at the same moment (activation, plan switch). Nothing was
                // saved; running the sync again is safe and picks up what is still missing.
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = Localizer.Value["GeneralError"] },] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<long>> GrantSubscriptionAsync([NotNull] GrantUserSubscriptionRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();

                var planExists = await uow.GetRepository<SubscriptionPlan>()
                    .GetManyQueryable(t => t.Id == requestDto.SubscriptionPlanId)
                    .AnyAsync();
                if (!planExists)
                {
                    return new(OperationResult.NotFound) { Data = 0, Errors = [new() { Message = Localizer.Value["SubscriptionPlanNotFound"] },] };
                }

                var start = DateTimeOffset.UtcNow;
                var subscription = new UserSubscription
                {
                    UserId = requestDto.UserId,
                    SubscriptionPlanId = requestDto.SubscriptionPlanId,
                    Status = UserSubscriptionStatus.Active,
                    CreationDate = start,
                    StartDate = start,
                    ExpirationDate = requestDto.BillingInterval.CalculateEndDate(start),
                    // Comped - no payment was ever taken for this subscription.
                    PricePaid = 0,
                    Currency = Currency.USD,
                    BillingInterval = requestDto.BillingInterval,
                };
                uow.GetRepository<UserSubscription>().Add(subscription);
                _ = await uow.SaveChangesAsync();

                await CreateQuotasAsync(uow, requestDto.SubscriptionPlanId, requestDto.BillingInterval, subscription.Id);

                return new(OperationResult.Succeeded) { Data = subscription.Id };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = 0, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> ExtendSubscriptionAsync(long userSubscriptionId, int days)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<UserSubscription>();

                var sub = await repository.GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .Select(t => new { t.ExpirationDate })
                    .FirstOrDefaultAsync();
                if (sub is null)
                {
                    return new(OperationResult.NotFound) { Data = false, Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                // Extends from the subscription's own current ExpirationDate, not "now" - same anchoring as RenewSubscriptionAsync.
                var newExpirationDate = (sub.ExpirationDate ?? DateTimeOffset.UtcNow).AddDays(days);

                var affected = await repository.GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.ExpirationDate, newExpirationDate));

                return new(OperationResult.Succeeded) { Data = affected > 0 };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// <paramref name="newBillingInterval"/> is the subscription's own current interval unless the caller
        /// (<c>SubscriptionService.SwitchSubscriptionPlanAsync</c>) is also moving it to a bigger one - see
        /// <c>SwitchSubscriptionPlanRequestDto.BillingInterval</c>. Always passed explicitly (not re-read here)
        /// so this method has one source of truth for it, matching what was actually resolved/priced/sent to
        /// the gateway.
        /// </summary>
        public async Task<ResultData<bool>> ApplyPlanSwitchAsync(long userSubscriptionId, long newSubscriptionPlanId, decimal newPricePaid, BillingInterval newBillingInterval)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();

                var affected = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t
                        .SetProperty(p => p.SubscriptionPlanId, newSubscriptionPlanId)
                        .SetProperty(p => p.PricePaid, newPricePaid)
                        .SetProperty(p => p.BillingInterval, newBillingInterval)
                        .SetProperty(p => p.PendingSwitchSubscriptionPlanId, (long?)null)
                        .SetProperty(p => p.PendingSwitchPricePaid, (decimal?)null)
                        // Release the SwitchSubscriptionPlanAsync claim now that the switch actually completed -
                        // no need to wait out its TTL.
                        .SetProperty(p => p.SwitchLockedUntil, (DateTimeOffset?)null));
                if (affected == 0)
                {
                    return new(OperationResult.Succeeded) { Data = false };
                }

                // preserveUsage: true - this is a mid-cycle upgrade, not a new period. The prorated invoice only
                // charges the remaining-period difference, so consumption already made this period must carry
                // forward rather than being wiped - see CreateQuotasAsync's preserveUsage doc.
                await CreateQuotasAsync(uow, newSubscriptionPlanId, newBillingInterval, userSubscriptionId, preserveUsage: true);

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> RequestPlanSwitchAsync(long userSubscriptionId, long newSubscriptionPlanId, decimal newPricePaid, BillingInterval newBillingInterval)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var affected = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t
                        .SetProperty(p => p.PendingSwitchSubscriptionPlanId, newSubscriptionPlanId)
                        .SetProperty(p => p.PendingSwitchPricePaid, newPricePaid)
                        .SetProperty(p => p.PendingSwitchBillingInterval, newBillingInterval)
                        // Release the SwitchSubscriptionPlanAsync claim - the deferred switch itself only
                        // recorded intent here (the real plan swap happens later, at renewal), but the claim's
                        // job was just to stop a second concurrent request from also calling Stripe, which is
                        // already done by the time this runs.
                        .SetProperty(p => p.SwitchLockedUntil, (DateTimeOffset?)null));

                return new(OperationResult.Succeeded) { Data = affected > 0 };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }
    }
}
