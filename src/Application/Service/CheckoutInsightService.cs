namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Checkout;
    using GamaEdtech.Data.Dto.Dashboard;
    using GamaEdtech.Data.Dto.Referral;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>See <see cref="ICheckoutInsightService"/> and docs/business/purchase-funnel.md.</summary>
    public class CheckoutInsightService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<CheckoutInsightService>> localizer, Lazy<ILogger<CheckoutInsightService>> logger
        , Lazy<IGenericFactory<IRecurringPaymentGatewayProvider, PaymentGateway>> recurringGatewayFactory)
        : LocalizableServiceBase<CheckoutInsightService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), ICheckoutInsightService
    {
        /// <summary>Checkouts looked up in one run; each is two calls to the gateway.</summary>
        private const int LookupsPerRun = 100;
        private const int MaxFailedLookups = 3;
        private const int MaxDeclineCodeLength = 50;
        private const int TopContentCount = 50;

        public async Task RecordCheckoutAsync(long paymentId, CheckoutSourceDto? source)
        {
            try
            {
                var path = CheckoutSourceRules.Path(source?.Path);
                var (contentType, contentId) = CheckoutSourceRules.Content(path);
                var referrer = CheckoutSourceRules.Referrer(source?.Referrer);
                var utmSource = CheckoutSourceRules.Text(source?.UtmSource);
                var utmMedium = CheckoutSourceRules.Text(source?.UtmMedium);

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                uow.GetRepository<CheckoutInsight>().Add(new()
                {
                    PaymentId = paymentId,
                    CreationDate = DateTimeOffset.UtcNow,
                    Country = CheckoutSourceRules.Country(source?.Country),
                    Device = CheckoutSourceRules.Device(source?.Device),
                    Platform = CheckoutSourceRules.Platform(source?.Platform),
                    Path = path,
                    ContentType = contentType,
                    ContentId = contentId,
                    // A page that sent nothing (an old tab, still open from before this existed) isn't a direct visit.
                    Channel = path is null ? null : CheckoutSourceRules.Channel(referrer, utmSource, utmMedium),
                    Referrer = referrer,
                    UtmSource = utmSource,
                    UtmMedium = utmMedium,
                    UtmCampaign = CheckoutSourceRules.Text(source?.UtmCampaign),
                });
                _ = await uow.SaveChangesAsync();
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
            }
        }

        public async Task<ResultData<int>> EnrichCheckoutsAsync()
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<CheckoutInsight>();
                var insights = repository.GetManyQueryable();
                var waiting = await uow.GetRepository<Payment>()
                    .GetManyQueryable(t => t.Kind == PaymentKind.NewSubscription && t.Gateway == PaymentGateway.Stripe && t.TransactionId != null
                        && t.Status != PaymentStatus.Pending
                        && !insights.Any(i => i.PaymentId == t.Id && (i.CheckedDate != null || i.FailedLookups >= MaxFailedLookups)))
                    .OrderByDescending(t => t.Id)
                    .Select(t => new { t.Id, t.TransactionId, t.CreationDate })
                    .Take(LookupsPerRun)
                    .ToListAsync();
                if (waiting.Count == 0)
                {
                    return new(OperationResult.Succeeded) { Data = 0 };
                }

                List<long> paymentIds = [.. waiting.Select(t => t.Id)];
                var known = await repository.GetManyQueryable(t => paymentIds.Contains(t.PaymentId), tracking: true).ToDictionaryAsync(t => t.PaymentId);
                var provider = recurringGatewayFactory.Value.GetProvider(PaymentGateway.Stripe)!;
                var filled = 0;
                foreach (var payment in waiting)
                {
                    var outcome = await provider.GetCheckoutOutcomeAsync(payment.TransactionId!);
                    if (outcome.OperationResult is OperationResult.Failed)
                    {
                        // The gateway is down or refuses the key: the rest would fail too. The next run carries on.
                        Logger.Value.LogWarning("EnrichCheckouts stopped after {Filled}: {Error}", filled, outcome.Errors?.FirstOrDefault().Message);
                        break;
                    }

                    if (!known.TryGetValue(payment.Id, out var insight))
                    {
                        insight = new() { PaymentId = payment.Id, CreationDate = payment.CreationDate };
                        repository.Add(insight);
                    }

                    if (outcome.OperationResult is OperationResult.Succeeded && outcome.Data is not null)
                    {
                        var code = outcome.Data.DeclineCode;
                        insight.CheckedDate = DateTimeOffset.UtcNow;
                        insight.TriedCard = outcome.Data.TriedCard;
                        insight.DeclineCode = code is { Length: > MaxDeclineCodeLength } ? code[..MaxDeclineCodeLength] : code;
                        insight.CardCountry = CheckoutSourceRules.Country(outcome.Data.CardCountry);
                        filled++;
                    }
                    else
                    {
                        insight.FailedLookups++;
                    }
                }

                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = filled };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<PurchaseFunnelDto>> GetPurchaseFunnelAsync([NotNull] PurchaseFunnelRequestDto requestDto)
        {
            try
            {
                var zone = requestDto.TimeZone ?? TimeZoneInfo.Utc;
                var (from, to) = DashboardRange.Resolve(requestDto.StartDate, requestDto.EndDate, DashboardRange.LocalDay(DateTimeOffset.UtcNow, zone), zone);
                var days = DashboardRange.Days(from, to, zone);
                var (previousFrom, _) = DashboardRange.Resolve(days[0].AddDays(-days.Count), days[0].AddDays(-1), days[0], zone);

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var insights = uow.GetRepository<CheckoutInsight>().GetManyQueryable();
                var payments = uow.GetRepository<Payment>().GetManyQueryable();

                var loaded = await (from payment in payments
                                    where payment.Kind == PaymentKind.NewSubscription && payment.CreationDate >= previousFrom && payment.CreationDate < to
                                    join insight in insights on payment.Id equals insight.PaymentId into joined
                                    from insight in joined.DefaultIfEmpty()
                                    select new
                                    {
                                        payment.UserId,
                                        payment.CreationDate,
                                        payment.Status,
                                        payment.Currency,
                                        payment.Amount,
                                        payment.BaseCurrencyAmount,
                                        payment.TransactionId,
                                        CampaignTitle = payment.Campaign!.Title,
                                        PlanId = (long?)payment.UserSubscription!.SubscriptionPlanId,
                                        PlanTitle = payment.UserSubscription.SubscriptionPlan!.Title,
                                        BillingInterval = (BillingInterval?)payment.UserSubscription.BillingInterval,
                                        Insight = insight,
                                    }).ToListAsync();

                // A payment that never got a transaction id failed before the customer saw a checkout: our error, not a step they took.
                var all = loaded.Where(t => t.TransactionId is not null || t.Status != PaymentStatus.Failed)
                    .Select(t => new
                    {
                        NotChecked = t.Status != PaymentStatus.Pending && t.Insight?.CheckedDate is null,
                        Row = new CheckoutRowDto
                        {
                            UserId = t.UserId,
                            CreationDate = t.CreationDate,
                            Paid = t.Status == PaymentStatus.Paid || t.Status == PaymentStatus.Refunded,
                            Failed = t.Status == PaymentStatus.Failed,
                            TriedCard = t.Insight?.TriedCard ?? false,
                            Usd = t.Status == PaymentStatus.Paid ? ReferralTerms.PaymentUsd(t.Currency.Name, t.Amount, t.BaseCurrencyAmount) ?? 0m : 0m,
                            DeclineCode = t.Status == PaymentStatus.Failed ? t.Insight?.DeclineCode : null,
                            // Payments from before the visitor's country was recorded only have the card's.
                            Country = t.Insight?.Country ?? t.Insight?.CardCountry,
                            Device = t.Insight?.Device,
                            Platform = t.Insight?.Platform,
                            Channel = t.Insight?.Channel,
                            Campaign = t.CampaignTitle ?? t.Insight?.UtmCampaign,
                            ContentType = t.Insight?.ContentType,
                            ContentId = t.Insight?.ContentId,
                            SubscriptionPlanId = t.PlanId,
                            PlanTitle = t.PlanTitle,
                            BillingInterval = t.BillingInterval?.Name,
                        },
                    })
                    .Where(t => Matches(t.Row, requestDto))
                    .ToList();

                var current = all.Where(t => t.Row.CreationDate >= from).ToList();
                List<CheckoutRowDto> rows = [.. current.Select(t => t.Row)];
                List<CheckoutRowDto> previous = [.. all.Where(t => t.Row.CreationDate < from).Select(t => t.Row)];

                var titles = await ContentTitlesAsync(uow, rows);
                var countries = await WithTotalRevenueAsync(uow, PurchaseFunnelRules.Group(rows, t => t.Country), requestDto, from, to);

                var byDay = rows.ToLookup(t => DashboardRange.LocalDay(t.CreationDate, zone));
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        From = from,
                        ToExclusive = to,
                        Totals = PurchaseFunnelRules.Count(rows),
                        Previous = PurchaseFunnelRules.Count(previous),
                        NotChecked = current.Count(t => t.NotChecked),
                        Countries = countries,
                        Devices = PurchaseFunnelRules.Group(rows, t => t.Device),
                        Platforms = PurchaseFunnelRules.Group(rows, t => t.Platform),
                        Channels = PurchaseFunnelRules.Group(rows, t => t.Channel),
                        Campaigns = PurchaseFunnelRules.Group([.. rows.Where(t => t.Campaign is not null)], t => t.Campaign),
                        Plans = PurchaseFunnelRules.Group(rows, t => $"{t.SubscriptionPlanId}-{t.BillingInterval}", t => $"{t.PlanTitle} ({t.BillingInterval})"),
                        Boards = PurchaseFunnelRules.Group([.. rows.Where(t => Board(t) is not null)], Board),
                        Content = [.. rows.Where(t => t.ContentType is not null && t.ContentId is not null)
                            .GroupBy(t => (Type: t.ContentType!, Id: t.ContentId!.Value))
                            .Select(g => new FunnelContentDto
                            {
                                ContentType = g.Key.Type,
                                ContentId = g.Key.Id,
                                Title = titles.GetValueOrDefault(g.Key).Title,
                                Board = titles.GetValueOrDefault(g.Key).Board,
                                Counts = PurchaseFunnelRules.Count([.. g]),
                            })
                            .OrderByDescending(t => t.Counts.Paid).ThenByDescending(t => t.Counts.People).ThenByDescending(t => t.ContentId)
                            .Take(TopContentCount)],
                        DeclineReasons = PurchaseFunnelRules.Declines(rows),
                        Daily = [.. days.Select(day => new FunnelDayDto
                        {
                            Date = day,
                            People = byDay[day].Select(t => t.UserId).Distinct().Count(),
                            Paid = byDay[day].Where(t => t.Paid).Select(t => t.UserId).Distinct().Count(),
                        })],
                    },
                };

                string? Board(CheckoutRowDto row) =>
                    row.ContentType is not null && row.ContentId is not null ? titles.GetValueOrDefault((row.ContentType, row.ContentId.Value)).Board : null;
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        private static bool Matches(CheckoutRowDto row, PurchaseFunnelRequestDto filter) =>
            (string.IsNullOrWhiteSpace(filter.Country) || row.Country == filter.Country)
            && (string.IsNullOrWhiteSpace(filter.Device) || row.Device == filter.Device)
            && (string.IsNullOrWhiteSpace(filter.Platform) || row.Platform == filter.Platform)
            && (string.IsNullOrWhiteSpace(filter.Channel) || row.Channel == filter.Channel)
            && (filter.SubscriptionPlanId is null || row.SubscriptionPlanId == filter.SubscriptionPlanId);

        /// <summary>
        /// Everything each country paid in the range, on the day the money came in: renewals and plan switches take the country of
        /// their subscription's first checkout, so a country with only renewals is added too. Skipped with another filter on, which a renewal has no value for.
        /// </summary>
        private static async Task<IReadOnlyList<FunnelGroupDto>> WithTotalRevenueAsync(IUnitOfWork uow, IReadOnlyList<FunnelGroupDto> countries, PurchaseFunnelRequestDto filter, DateTimeOffset from, DateTimeOffset to)
        {
            if (!string.IsNullOrWhiteSpace(filter.Device) || !string.IsNullOrWhiteSpace(filter.Platform) || !string.IsNullOrWhiteSpace(filter.Channel) || filter.SubscriptionPlanId is not null)
            {
                return countries;
            }

            var insights = uow.GetRepository<CheckoutInsight>().GetManyQueryable();
            var paid = await uow.GetRepository<Payment>()
                .GetManyQueryable(t => t.Status == PaymentStatus.Paid && t.UserSubscriptionId != null && (t.VerifyDate ?? t.CreationDate) >= from && (t.VerifyDate ?? t.CreationDate) < to)
                .Select(t => new
                {
                    t.Currency,
                    t.Amount,
                    t.BaseCurrencyAmount,
                    Country = insights.Where(i => i.Payment!.UserSubscriptionId == t.UserSubscriptionId).OrderBy(i => i.Id).Select(i => i.Country ?? i.CardCountry).FirstOrDefault(),
                })
                .ToListAsync();
            var totals = paid.ToLookup(t => t.Country, t => ReferralTerms.PaymentUsd(t.Currency.Name, t.Amount, t.BaseCurrencyAmount) ?? 0m);
            foreach (var country in countries)
            {
                country.TotalRevenueUsd = totals[country.Key].Sum();
            }

            var shown = countries.Select(t => t.Key).ToHashSet();
            return [.. countries, .. totals.Where(t => !shown.Contains(t.Key) && (string.IsNullOrWhiteSpace(filter.Country) || t.Key == filter.Country))
                .Select(t => new FunnelGroupDto { Key = t.Key, Counts = new(), TotalRevenueUsd = t.Sum() })
                .OrderByDescending(t => t.TotalRevenueUsd)];
        }

        /// <summary>The title and exam board of every source page in the rows.</summary>
        private static async Task<Dictionary<(string Type, long Id), (string? Title, string? Board)>> ContentTitlesAsync(IUnitOfWork uow, List<CheckoutRowDto> rows)
        {
            var result = new Dictionary<(string Type, long Id), (string? Title, string? Board)>();
            var boards = uow.GetRepository<CurriculumBoard, int>().GetManyQueryable();

            var ids = Ids("Paper");
            if (ids.Count > 0)
            {
                foreach (var item in await uow.GetRepository<PastPaper>().GetManyQueryable(t => ids.Contains(t.Id))
                    .Select(t => new { t.Id, t.Title, Board = boards.Where(b => b.Id == t.CurriculumBoardId).Select(b => b.Name).FirstOrDefault() }).ToListAsync())
                {
                    result[("Paper", item.Id)] = (item.Title, item.Board);
                }
            }

            ids = Ids("Exam");
            if (ids.Count > 0)
            {
                foreach (var item in await uow.GetRepository<Exam>().GetManyQueryable(t => ids.Contains(t.Id))
                    .Select(t => new { t.Id, t.Title, Board = boards.Where(b => b.Id == t.CurriculumBoardId).Select(b => b.Name).FirstOrDefault() }).ToListAsync())
                {
                    result[("Exam", item.Id)] = (item.Title, item.Board);
                }
            }

            ids = Ids("Tutorial");
            if (ids.Count > 0)
            {
                foreach (var item in await uow.GetRepository<Tutorial>().GetManyQueryable(t => ids.Contains(t.Id))
                    .Select(t => new { t.Id, t.Title, Board = boards.Where(b => b.Id == t.CurriculumBoardId).Select(b => b.Name).FirstOrDefault() }).ToListAsync())
                {
                    result[("Tutorial", item.Id)] = (item.Title, item.Board);
                }
            }

            ids = Ids("Post");
            if (ids.Count > 0)
            {
                foreach (var item in await uow.GetRepository<Post>().GetManyQueryable(t => ids.Contains(t.Id)).Select(t => new { t.Id, t.Title }).ToListAsync())
                {
                    result[("Post", item.Id)] = (item.Title, null);
                }
            }

            return result;

            List<long> Ids(string type) => [.. rows.Where(t => t.ContentType == type && t.ContentId is not null).Select(t => t.ContentId!.Value).Distinct()];
        }
    }
}
