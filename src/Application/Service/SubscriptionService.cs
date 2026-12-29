namespace GamaEdtech.Application.Service
{
    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.Linq;
    using System.Reflection;
    using System.Security.Cryptography;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Core.Extensions.Linq;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Specification;
    using GamaEdtech.Common.DataAccess.Specification.Impl;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Checkout;
    using GamaEdtech.Data.Dto.ApplicationSettings;
    using GamaEdtech.Data.Dto.Campaign;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Domain.Specification;
    using GamaEdtech.Domain.Specification.Subscription;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.DataProtection;
    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    public class SubscriptionService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor, Lazy<IStringLocalizer<SubscriptionService>> localizer
        , Lazy<ILogger<SubscriptionService>> logger, Lazy<IPaymentService> paymentService, Lazy<IConfiguration> configuration
        , Lazy<ISubscriptionQuotaService> subscriptionQuotaService, Lazy<IGenericFactory<IRecurringPaymentGatewayProvider, PaymentGateway>> recurringGatewayFactory
        , Lazy<IIdentityService> identityService, Lazy<IEmailService> emailService, Lazy<IApplicationSettingsService> applicationSettingsService
        , Lazy<IDataProtectionProvider> dataProtectionProvider, Lazy<ITwoFactorService> twoFactorService, Lazy<ICampaignService> campaignService)
        : LocalizableServiceBase<SubscriptionService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), ISubscriptionService
    {
        /// <summary>
        /// Data Protection purpose of the checkout recovery link token. No time limit in the token itself: the offer row's
        /// ExpirationDate decides, so the page can say "expired" rather than "invalid link".
        /// </summary>
        private const string CheckoutRecoveryOfferProtectorPurpose = "CheckoutRecoveryOffer";

        public async Task<ResultData<ListDataSource<SubscriptionPlanDto>>> GetSubscriptionPlansAsync(ListRequestDto<SubscriptionPlan>? requestDto = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<SubscriptionPlan>().GetManyQueryable(requestDto?.Specification).FilterListAsync(requestDto?.PagingDto);
                var lst = await result.List.Select(t => new SubscriptionPlanDto
                {
                    Id = t.Id,
                    Title = t.Title,
                    Polygon = t.Polygon,
                    IsActive = t.IsActive,
                    Highlight = t.Highlight,
                    Prices = t.Prices.Select(p => new SubscriptionPlanPriceDto
                    {
                        Id = p.Id,
                        SubscriptionPlanId = p.SubscriptionPlanId,
                        CountryCode = p.CountryCode,
                        Currency = p.Currency,
                        Price = p.Price,
                        BillingInterval = p.BillingInterval,
                    }).ToList(),
                }).ToListAsync();

                await AttachFeatureGroupsAsync(uow, lst);
                return new(OperationResult.Succeeded) { Data = new() { List = lst, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<SubscriptionPlanDto>> GetSubscriptionPlanAsync([NotNull] ISpecification<SubscriptionPlan> specification)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var subscriptionPlan = await uow.GetRepository<SubscriptionPlan>().GetManyQueryable(specification).Select(t => new SubscriptionPlanDto
                {
                    Id = t.Id,
                    Title = t.Title,
                    Polygon = t.Polygon,
                    IsActive = t.IsActive,
                    Highlight = t.Highlight,
                    Prices = t.Prices.Select(p => new SubscriptionPlanPriceDto
                    {
                        Id = p.Id,
                        SubscriptionPlanId = p.SubscriptionPlanId,
                        CountryCode = p.CountryCode,
                        Currency = p.Currency,
                        Price = p.Price,
                        BillingInterval = p.BillingInterval,
                    }).ToList(),
                }).FirstOrDefaultAsync();

                if (subscriptionPlan is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["SubscriptionPlanNotFound"] },] };
                }

                await AttachFeatureGroupsAsync(uow, [subscriptionPlan]);
                return new(OperationResult.Succeeded) { Data = subscriptionPlan };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// One batched query for however many plans were just fetched (not N+1), then grouped in-memory by
        /// FeatureGroupKey and attached - avoids relying on EF Core to translate a nested GroupBy inside the
        /// plans' own Select projection.
        /// </summary>
        private static async Task AttachFeatureGroupsAsync(IUnitOfWork uow, IReadOnlyCollection<SubscriptionPlanDto> plans)
        {
            var planIds = plans.Select(p => p.Id).ToList();
            var rows = await uow.GetRepository<SubscriptionPlanFeature>()
                .GetManyQueryable(f => planIds.Contains(f.SubscriptionPlanId))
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

            foreach (var plan in plans)
            {
                // A group has one row per (FeatureId x BillingInterval) it was defined at - collapse those back
                // down to a distinct feature list and a distinct per-interval limit list.
                plan.FeatureGroups = rows.Where(f => f.SubscriptionPlanId == plan.Id)
                    .GroupBy(f => f.FeatureGroupKey ?? $"single:{f.FeatureId}")
                    .Select(g =>
                    {
                        var first = g.First();
                        return new PlanFeatureGroupDto
                        {
                            Features = g.GroupBy(f => f.FeatureId)
                                .Select(f => new PlanFeatureDto { FeatureId = f.Key, FeatureCode = f.First().FeatureCode, FeatureName = f.First().FeatureName })
                                .ToList(),
                            Limits = g.GroupBy(f => f.BillingInterval)
                                .Select(l => new PlanFeatureLimitDto { BillingInterval = l.Key, Limit = l.First().Limit })
                                .ToList(),
                            // Resolved once here: the pool's description when pooled, else this feature's own -
                            // callers never need to choose between two description fields themselves.
                            Description = first.FeatureGroupDescription ?? first.FeatureDescription,
                        };
                    })
                    .ToList();
            }
        }

        public async Task<ResultData<long>> ManageSubscriptionPlanAsync([NotNull] ManageSubscriptionPlanRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<SubscriptionPlan>();
                SubscriptionPlan? subscriptionPlan = null;

                if (requestDto.Id.HasValue)
                {
                    subscriptionPlan = await repository.GetAsync(requestDto.Id.Value);
                    if (subscriptionPlan is null)
                    {
                        return new(OperationResult.NotFound)
                        {
                            Errors = [new() { Message = Localizer.Value["SubscriptionPlanNotFound"] },],
                        };
                    }

                    subscriptionPlan.Title = requestDto.Title ?? subscriptionPlan.Title;
                    subscriptionPlan.Polygon = requestDto.Polygon ?? subscriptionPlan.Polygon;
                    subscriptionPlan.IsActive = requestDto.IsActive ?? subscriptionPlan.IsActive;
                    subscriptionPlan.Highlight = requestDto.Highlight ?? subscriptionPlan.Highlight;

                    _ = repository.Update(subscriptionPlan);
                }
                else
                {
                    subscriptionPlan = new SubscriptionPlan
                    {
                        Title = requestDto.Title,
                        Polygon = requestDto.Polygon,
                        IsActive = requestDto.IsActive.GetValueOrDefault(),
                        Highlight = requestDto.Highlight.GetValueOrDefault(),
                    };
                    repository.Add(subscriptionPlan);
                }

                _ = await uow.SaveChangesAsync();

                return new(OperationResult.Succeeded) { Data = subscriptionPlan.Id };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<bool>> RemoveSubscriptionPlanAsync([NotNull] ISpecification<SubscriptionPlan> specification)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<SubscriptionPlan>();
                var subscriptionPlan = await repository.GetAsync(specification);
                if (subscriptionPlan is null)
                {
                    return new(OperationResult.NotFound)
                    {
                        Data = false,
                        Errors = [new() { Message = Localizer.Value["SubscriptionPlanNotFound"] },],
                    };
                }

                var inUse = await uow.GetRepository<UserSubscription>().GetManyQueryable(t => t.SubscriptionPlanId == subscriptionPlan.Id).AnyAsync();
                if (inUse)
                {
                    return new(OperationResult.NotValid)
                    {
                        Data = false,
                        Errors = [new() { Message = Localizer.Value["SubscriptionPlanInUse"] },],
                    };
                }

                repository.Remove(subscriptionPlan);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, },] };
            }
        }

        public async Task<ResultData<ListDataSource<FeatureDto>>> GetFeaturesAsync(ListRequestDto<Feature>? requestDto = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<Feature, int>().GetManyQueryable(requestDto?.Specification).FilterListAsync(requestDto?.PagingDto);
                var lst = await result.List.Select(t => new FeatureDto
                {
                    Id = t.Id,
                    Code = t.Code,
                    Name = t.Name,
                    Description = t.Description,
                    IsActive = t.IsActive,
                }).ToListAsync();
                return new(OperationResult.Succeeded) { Data = new() { List = lst, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public IReadOnlyList<string> GetFeatureCodes() =>
            [.. typeof(FeatureCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string))
                .Select(f => (string)f.GetRawConstantValue()!)];

        public async Task<ResultData<int>> ManageFeatureAsync([NotNull] ManageFeatureRequestDto requestDto)
        {
            try
            {
                if (requestDto.Code is not null && !GetFeatureCodes().Contains(requestDto.Code, StringComparer.Ordinal))
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["InvalidFeatureCode"] },] };
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<Feature, int>();
                Feature? feature;

                if (requestDto.Id.HasValue)
                {
                    feature = await repository.GetAsync(requestDto.Id.Value);
                    if (feature is null)
                    {
                        return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["FeatureNotFound"] },] };
                    }

                    feature.Code = requestDto.Code ?? feature.Code;
                    feature.Name = requestDto.Name ?? feature.Name;
                    feature.Description = requestDto.Description ?? feature.Description;
                    feature.IsActive = requestDto.IsActive ?? feature.IsActive;
                    _ = repository.Update(feature);
                }
                else
                {
                    feature = new Feature
                    {
                        Code = requestDto.Code,
                        Name = requestDto.Name,
                        Description = requestDto.Description,
                        IsActive = requestDto.IsActive.GetValueOrDefault(),
                        CreationDate = DateTimeOffset.UtcNow,
                    };
                    repository.Add(feature);
                }

                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = feature.Id };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> RemoveFeatureAsync([NotNull] ISpecification<Feature> specification)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<Feature, int>();
                var feature = await repository.GetAsync(specification);
                if (feature is null)
                {
                    return new(OperationResult.NotFound) { Data = false, Errors = [new() { Message = Localizer.Value["FeatureNotFound"] },] };
                }

                repository.Remove(feature);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<IEnumerable<PlanFeatureGroupDto>>> GetPlanFeaturesAsync(long subscriptionPlanId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var rows = await uow.GetRepository<SubscriptionPlanFeature>().GetManyQueryable(t => t.SubscriptionPlanId == subscriptionPlanId)
                    .Select(t => new
                    {
                        t.FeatureId,
                        FeatureCode = t.Feature!.Code,
                        FeatureName = t.Feature.Name,
                        FeatureDescription = t.Feature.Description,
                        t.BillingInterval,
                        t.Limit,
                        t.FeatureGroupKey,
                        t.FeatureGroupDescription,
                    })
                    .ToListAsync();

                // Grouped in-memory against the same small per-plan result set - no extra round trip. Mirrors
                // SetPlanFeaturesAsync's write shape (FeatureGroups: [{ FeatureIds, Limits, Description }]).
                // A group has one row per (FeatureId x BillingInterval) it was defined at - collapse those back
                // down to a distinct feature list and a distinct per-interval limit list.
                var lst = rows.GroupBy(t => t.FeatureGroupKey ?? $"single:{t.FeatureId}")
                    .Select(g =>
                    {
                        var first = g.First();
                        return new PlanFeatureGroupDto
                        {
                            Features = g.GroupBy(t => t.FeatureId)
                                .Select(f => new PlanFeatureDto { FeatureId = f.Key, FeatureCode = f.First().FeatureCode, FeatureName = f.First().FeatureName })
                                .ToList(),
                            Limits = g.GroupBy(t => t.BillingInterval)
                                .Select(l => new PlanFeatureLimitDto { BillingInterval = l.Key, Limit = l.First().Limit })
                                .ToList(),
                            // Resolved once here: the pool's description when pooled, else this feature's own.
                            Description = first.FeatureGroupDescription ?? first.FeatureDescription,
                        };
                    }).ToList();
                return new(OperationResult.Succeeded) { Data = lst };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> SetPlanFeaturesAsync([NotNull] SetPlanFeaturesRequestDto requestDto)
        {
            try
            {
                var allFeatureIds = requestDto.FeatureGroups.SelectMany(g => g.FeatureIds).ToList();
                if (requestDto.FeatureGroups.Any(g => !g.FeatureIds.Any()) || allFeatureIds.Count != allFeatureIds.Distinct().Count())
                {
                    return new(OperationResult.NotValid) { Data = false, Errors = [new() { Message = Localizer.Value["InvalidFeatureGroup"] },] };
                }

                // A pool has no single feature to describe it - unlike a single-feature entry, which already
                // has Feature.Description to display, so Description isn't required there.
                if (requestDto.FeatureGroups.Any(g => g.FeatureIds.Count() > 1 && string.IsNullOrWhiteSpace(g.Description)))
                {
                    return new(OperationResult.NotValid) { Data = false, Errors = [new() { Message = Localizer.Value["FeatureGroupDescriptionRequired"] },] };
                }

                // Each group needs at most one Limit entry per BillingInterval - two conflicting numbers for the
                // same interval would be ambiguous (which one wins?).
                if (requestDto.FeatureGroups.Any(g => g.Limits.Select(l => l.BillingInterval).Distinct().Count() != g.Limits.Count()))
                {
                    return new(OperationResult.NotValid) { Data = false, Errors = [new() { Message = Localizer.Value["DuplicateBillingIntervalInFeatureGroup"] },] };
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<SubscriptionPlanFeature>();

                var existing = await repository.GetManyQueryable(t => t.SubscriptionPlanId == requestDto.SubscriptionPlanId, tracking: true).ToListAsync();
                foreach (var item in existing)
                {
                    repository.Remove(item);
                }

                foreach (var group in requestDto.FeatureGroups)
                {
                    var featureIds = group.FeatureIds.ToList();
                    // Server-generated, never admin-typed: a group of 2+ features pools onto one quota via a shared
                    // key that's purely a DB implementation detail - callers express pooling as FeatureIds, not a key.
                    // The same key is reused across every interval row of the group - which features are pooled
                    // together is interval-invariant, only the Limit number varies per interval.
                    var featureGroupKey = featureIds.Count > 1 ? Guid.NewGuid().ToString("N") : null;
                    foreach (var featureId in featureIds)
                    {
                        foreach (var limit in group.Limits)
                        {
                            repository.Add(new SubscriptionPlanFeature
                            {
                                SubscriptionPlanId = requestDto.SubscriptionPlanId,
                                FeatureId = featureId,
                                BillingInterval = limit.BillingInterval,
                                Limit = limit.Limit,
                                FeatureGroupKey = featureGroupKey,
                                FeatureGroupDescription = featureGroupKey is null ? null : group.Description,
                            });
                        }
                    }
                }

                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<ListDataSource<SubscriptionPlanPriceDto>>> GetPlanPricesAsync(ListRequestDto<SubscriptionPlanPrice>? requestDto = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<SubscriptionPlanPrice>().GetManyQueryable(requestDto?.Specification).FilterListAsync(requestDto?.PagingDto);
                var lst = await result.List.Select(t => new SubscriptionPlanPriceDto
                {
                    Id = t.Id,
                    SubscriptionPlanId = t.SubscriptionPlanId,
                    CountryCode = t.CountryCode,
                    Currency = t.Currency,
                    Price = t.Price,
                    BillingInterval = t.BillingInterval,
                }).ToListAsync();
                return new(OperationResult.Succeeded) { Data = new() { List = lst, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<long>> ManagePlanPriceAsync([NotNull] ManageSubscriptionPlanPriceRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<SubscriptionPlanPrice>();
                SubscriptionPlanPrice? price;

                if (requestDto.Id.HasValue)
                {
                    price = await repository.GetAsync(requestDto.Id.Value);
                    if (price is null)
                    {
                        return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["SubscriptionPlanPriceNotFound"] },] };
                    }

                    price.CountryCode = requestDto.CountryCode;
                    price.Currency = requestDto.Currency;
                    price.Price = requestDto.Price;
                    price.BillingInterval = requestDto.BillingInterval;
                    _ = repository.Update(price);
                }
                else
                {
                    price = new SubscriptionPlanPrice
                    {
                        SubscriptionPlanId = requestDto.SubscriptionPlanId,
                        CountryCode = requestDto.CountryCode,
                        Currency = requestDto.Currency,
                        Price = requestDto.Price,
                        BillingInterval = requestDto.BillingInterval,
                    };
                    repository.Add(price);
                }

                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = price.Id };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> RemovePlanPriceAsync([NotNull] ISpecification<SubscriptionPlanPrice> specification)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<SubscriptionPlanPrice>();
                var price = await repository.GetAsync(specification);
                if (price is null)
                {
                    return new(OperationResult.NotFound) { Data = false, Errors = [new() { Message = Localizer.Value["SubscriptionPlanPriceNotFound"] },] };
                }

                repository.Remove(price);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<ListDataSource<GatewayMappingDto>>> GetGatewayMappingsAsync(ListRequestDto<SubscriptionPlanGatewayMapping>? requestDto = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<SubscriptionPlanGatewayMapping>().GetManyQueryable(requestDto?.Specification).FilterListAsync(requestDto?.PagingDto);
                var lst = await result.List.Select(t => new GatewayMappingDto
                {
                    Id = t.Id,
                    SubscriptionPlanPriceId = t.SubscriptionPlanPriceId,
                    Gateway = t.Gateway,
                    ExternalProductId = t.ExternalProductId,
                    ExternalPlanId = t.ExternalPlanId,
                }).ToListAsync();
                return new(OperationResult.Succeeded) { Data = new() { List = lst, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<long>> ManageGatewayMappingAsync([NotNull] ManageGatewayMappingRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<SubscriptionPlanGatewayMapping>();
                SubscriptionPlanGatewayMapping? mapping;

                if (requestDto.Id.HasValue)
                {
                    mapping = await repository.GetAsync(requestDto.Id.Value);
                    if (mapping is null)
                    {
                        return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["GatewayMappingNotFound"] },] };
                    }

                    mapping.Gateway = requestDto.Gateway;
                    mapping.ExternalProductId = requestDto.ExternalProductId;
                    mapping.ExternalPlanId = requestDto.ExternalPlanId;
                    _ = repository.Update(mapping);
                }
                else
                {
                    mapping = new SubscriptionPlanGatewayMapping
                    {
                        SubscriptionPlanPriceId = requestDto.SubscriptionPlanPriceId,
                        Gateway = requestDto.Gateway,
                        ExternalProductId = requestDto.ExternalProductId,
                        ExternalPlanId = requestDto.ExternalPlanId,
                    };
                    repository.Add(mapping);
                }

                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = mapping.Id };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> RemoveGatewayMappingAsync([NotNull] ISpecification<SubscriptionPlanGatewayMapping> specification)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<SubscriptionPlanGatewayMapping>();
                var mapping = await repository.GetAsync(specification);
                if (mapping is null)
                {
                    return new(OperationResult.NotFound) { Data = false, Errors = [new() { Message = Localizer.Value["GatewayMappingNotFound"] },] };
                }

                repository.Remove(mapping);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<SubscriptionPlanPriceDto>> ResolvePriceAsync([NotNull] ResolvePriceRequestDto requestDto)
        {
            try
            {
                var regionalPricingEnabled = configuration.Value.GetValue<bool>("Subscription:RegionalPricingEnabled");
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<SubscriptionPlanPrice>();

                SubscriptionPlanPrice? price;
                if (regionalPricingEnabled && !string.IsNullOrEmpty(requestDto.CountryCode))
                {
                    // Fetch both candidates in one round trip; prefer the country-specific row, fall back to the global default.
                    var candidates = await repository
                        .GetManyQueryable(t => t.SubscriptionPlanId == requestDto.SubscriptionPlanId && t.BillingInterval == requestDto.BillingInterval
                            && (t.CountryCode == requestDto.CountryCode || t.CountryCode == null))
                        .ToListAsync();
                    price = candidates.Find(t => t.CountryCode == requestDto.CountryCode) ?? candidates.Find(t => t.CountryCode is null);
                }
                else
                {
                    price = await repository.GetAsync(t => t.SubscriptionPlanId == requestDto.SubscriptionPlanId
                        && t.BillingInterval == requestDto.BillingInterval && t.CountryCode == null);
                }

                return price is null
                    ? new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["SubscriptionPlanPriceNotFound"] },] }
                    : new(OperationResult.Succeeded)
                    {
                        Data = new()
                        {
                            Id = price.Id,
                            SubscriptionPlanId = price.SubscriptionPlanId,
                            CountryCode = price.CountryCode,
                            Currency = price.Currency,
                            Price = price.Price,
                            BillingInterval = price.BillingInterval,
                        },
                    };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PurchaseSubscriptionResponseDto>> PurchaseSubscriptionAsync([NotNull] PurchaseSubscriptionRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var plan = await uow.GetRepository<SubscriptionPlan>().GetAsync(requestDto.SubscriptionPlanId);
                if (plan is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["SubscriptionPlanNotFound"] },] };
                }

                if (!plan.IsActive)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["PlanNotAvailable"] },] };
                }

                // A fresh purchase while an Active subscription already exists is exactly how a user ends up
                // double-billed - two independent Stripe subscriptions, each renewing (and charging) on its own
                // schedule, with nothing anywhere that merges or coordinates them. Found 2026-08-15 in
                // production (a user with simultaneously Active Alpha + Beta subscriptions, both auto-renewing
                // via Stripe). Rather than just rejecting, delegate to a plan/interval switch on the existing
                // subscription when that's achievable - see below - so a shared "subscribe to this plan" UI
                // component that always calls purchase gets the right behavior automatically instead of needing
                // to separately know when to call switch instead.
                var existingSubscription = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.UserId == requestDto.UserId && t.Status == UserSubscriptionStatus.Active)
                    .Select(t => new { t.Id, t.ExternalSubscriptionId })
                    .FirstOrDefaultAsync();
                if (existingSubscription is not null)
                {
                    // A recovery discount is for a first payment only - never carried into a plan switch.
                    if (requestDto.DiscountPercent.HasValue)
                    {
                        return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["CheckoutRecoveryOfferNotAvailable"] },] };
                    }

                    if (existingSubscription.ExternalSubscriptionId is null)
                    {
                        // Non-recurring (e.g. GamaTrain) - nothing to switch, and a second purchase would
                        // recreate exactly the duplicate-billing risk this whole guard exists to prevent.
                        return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["SubscriptionNotRecurring"] },] };
                    }

                    var switchResult = await SwitchSubscriptionPlanAsync(new()
                    {
                        UserId = requestDto.UserId,
                        SubscriptionPlanId = requestDto.SubscriptionPlanId,
                        BillingInterval = requestDto.BillingInterval,
                        Confirm = requestDto.Confirm,
                    });

                    return new(switchResult.OperationResult)
                    {
                        Errors = switchResult.Errors,
                        Data = switchResult.Data is null ? null : new()
                        {
                            UserSubscriptionId = existingSubscription.Id,
                            Switched = switchResult.Data.Success,
                            RequiresConfirmation = switchResult.Data.RequiresConfirmation,
                            PreviewAmount = switchResult.Data.PreviewAmount,
                            PreviewCurrency = switchResult.Data.PreviewCurrency,
                            PaymentProcessing = switchResult.Data.PaymentProcessing,
                            PaymentActionUrl = switchResult.Data.PaymentActionUrl,
                            EmailNotification = switchResult.Data.EmailNotification,
                        },
                    };
                }

                var priceResult = await ResolvePriceAsync(new() { SubscriptionPlanId = requestDto.SubscriptionPlanId, BillingInterval = requestDto.BillingInterval });
                if (priceResult.OperationResult is not OperationResult.Succeeded)
                {
                    return new(priceResult.OperationResult) { Errors = priceResult.Errors };
                }

                // A live sale campaign discounts this first payment, looked up here and never taken from the client
                // (docs/business/campaigns.md). Stripe only: the coupon is what makes it real. With a recovery offer too,
                // the larger discount wins; they never stack.
                var campaign = requestDto.Gateway == PaymentGateway.Stripe ? await campaignService.Value.GetCheckoutCampaignAsync(requestDto.UserId) : null;
                var (discountPercent, fromCampaign) = CampaignRules.PickDiscount(requestDto.DiscountPercent, campaign?.DiscountPercent);

                var subscriptionRepository = uow.GetRepository<UserSubscription>();
                var subscription = new UserSubscription
                {
                    UserId = requestDto.UserId,
                    SubscriptionPlanId = requestDto.SubscriptionPlanId,
                    Status = UserSubscriptionStatus.Pending,
                    CreationDate = DateTimeOffset.UtcNow,
                    PricePaid = priceResult.Data!.Price,
                    Currency = priceResult.Data.Currency,
                    BillingInterval = priceResult.Data.BillingInterval,
                };
                subscriptionRepository.Add(subscription);
                _ = await uow.SaveChangesAsync();

                // PricePaid above stays the full price: renewals are charged (and fall back to recording) the full price.
                // Only this first payment is discounted, by the Stripe coupon the checkout carries.
                var paymentResult = await paymentService.Value.CreatePaymentAsync(new()
                {
                    UserId = requestDto.UserId,
                    Amount = discountPercent.HasValue ? CheckoutRecoveryPricing.DiscountedPrice(priceResult.Data.Price, discountPercent.Value) : priceResult.Data.Price,
                    Currency = priceResult.Data.Currency,
                    Gateway = requestDto.Gateway,
                    Title = plan.Title,
                    Description = $"Subscription: {plan.Title}",
                    UserSubscriptionId = subscription.Id,
                    // A gateway that supports native recurring billing (Stripe) uses this to look up its
                    // SubscriptionPlanGatewayMapping and create a real recurring subscription instead of a
                    // one-time charge; ignored by gateways that don't (GamaTrain).
                    SubscriptionPlanPriceId = priceResult.Data.Id,
                    DiscountPercent = discountPercent,
                    CampaignId = fromCampaign ? campaign?.Id : null,
                    CampaignTitle = fromCampaign ? campaign?.Title : null,
                    Source = requestDto.Source,
                });

                if (paymentResult.OperationResult is not OperationResult.Succeeded)
                {
                    _ = await subscriptionRepository.GetManyQueryable(t => t.Id == subscription.Id && t.Status == UserSubscriptionStatus.Pending)
                        .ExecuteUpdateAsync(t => t.SetProperty(p => p.Status, UserSubscriptionStatus.Cancelled));
                    return new(paymentResult.OperationResult) { Errors = paymentResult.Errors };
                }

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        UserSubscriptionId = subscription.Id,
                        PaymentId = paymentResult.Data!.PaymentId,
                        Url = paymentResult.Data.Url,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<CreateCheckoutRecoveryOfferResponseDto>> CreateCheckoutRecoveryOfferAsync([NotNull] CreateCheckoutRecoveryOfferRequestDto requestDto)
        {
            try
            {
                var settings = (await applicationSettingsService.Value.GetApplicationSettingsAsync()).Data ?? new();
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<CheckoutRecoveryOffer>();
                var offer = new CheckoutRecoveryOffer
                {
                    UserId = requestDto.UserId,
                    AbandonedPaymentId = requestDto.AbandonedPaymentId,
                    SubscriptionPlanId = requestDto.SubscriptionPlanId,
                    BillingInterval = requestDto.BillingInterval,
                    DiscountPercent = CheckoutRecoveryPricing.DiscountPercent(settings),
                    CreationDate = DateTimeOffset.UtcNow,
                    ExpirationDate = DateTimeOffset.UtcNow.AddDays(CheckoutRecoveryPricing.OfferDays(settings)),
                };
                repository.Add(offer);
                _ = await uow.SaveChangesAsync();

                var token = dataProtectionProvider.Value.CreateProtector(CheckoutRecoveryOfferProtectorPurpose).Protect(offer.Id.ToString(CultureInfo.InvariantCulture));
                return new(OperationResult.Succeeded) { Data = new() { Token = token, DiscountPercent = offer.DiscountPercent, ExpirationDate = offer.ExpirationDate, } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<CheckoutRecoveryOfferDto>> GetCheckoutRecoveryOfferAsync(long userId, [NotNull] string token)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var (offer, error) = await LoadRedeemableCheckoutRecoveryOfferAsync(uow, userId, token);
                if (offer is null)
                {
                    return new(error.OperationResult) { Errors = error.Errors };
                }

                var priceResult = await ResolvePriceAsync(new() { SubscriptionPlanId = offer.SubscriptionPlanId, BillingInterval = offer.BillingInterval });
                if (priceResult.OperationResult is not OperationResult.Succeeded)
                {
                    return new(priceResult.OperationResult) { Errors = priceResult.Errors };
                }

                var planTitle = await uow.GetRepository<SubscriptionPlan>().GetManyQueryable(t => t.Id == offer.SubscriptionPlanId).Select(t => t.Title).FirstOrDefaultAsync();
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        SubscriptionPlanId = offer.SubscriptionPlanId,
                        PlanTitle = planTitle,
                        BillingInterval = offer.BillingInterval,
                        DiscountPercent = offer.DiscountPercent,
                        Price = priceResult.Data!.Price,
                        DiscountedPrice = CheckoutRecoveryPricing.DiscountedPrice(priceResult.Data.Price, offer.DiscountPercent),
                        Currency = priceResult.Data.Currency,
                        ExpirationDate = offer.ExpirationDate,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PurchaseSubscriptionResponseDto>> RedeemCheckoutRecoveryOfferAsync(long userId, [NotNull] string token, CheckoutSourceDto? source = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var (offer, error) = await LoadRedeemableCheckoutRecoveryOfferAsync(uow, userId, token);
                if (offer is null)
                {
                    return new(error.OperationResult) { Errors = error.Errors };
                }

                var result = await PurchaseSubscriptionAsync(new()
                {
                    UserId = userId,
                    SubscriptionPlanId = offer.SubscriptionPlanId,
                    BillingInterval = offer.BillingInterval,
                    Gateway = PaymentGateway.Stripe,
                    DiscountPercent = offer.DiscountPercent,
                    Source = source,
                });
                if (result.OperationResult is OperationResult.Succeeded && result.Data?.PaymentId > 0)
                {
                    _ = await uow.GetRepository<CheckoutRecoveryOffer>().GetManyQueryable(t => t.Id == offer.Id)
                        .ExecuteUpdateAsync(t => t.SetProperty(p => p.PaymentId, result.Data.PaymentId));
                }

                return result;
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// The caller's own, unexpired offer, as long as they still have never paid for a subscription. A bad token and
        /// someone else's offer answer the same NotFound, so a link can't be used to learn about another user.
        /// </summary>
        private async Task<(CheckoutRecoveryOffer? Offer, ResultData<bool> Error)> LoadRedeemableCheckoutRecoveryOfferAsync(IUnitOfWork uow, long userId, string token)
        {
            ResultData<bool> notFound = new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["CheckoutRecoveryOfferNotFound"] },] };

            long offerId;
            try
            {
                var unprotected = dataProtectionProvider.Value.CreateProtector(CheckoutRecoveryOfferProtectorPurpose).Unprotect(token);
                if (!long.TryParse(unprotected, NumberStyles.Integer, CultureInfo.InvariantCulture, out offerId))
                {
                    return (null, notFound);
                }
            }
            catch (CryptographicException)
            {
                return (null, notFound);
            }

            var offer = await uow.GetRepository<CheckoutRecoveryOffer>().GetAsync(t => t.Id == offerId && t.UserId == userId);
            if (offer is null)
            {
                return (null, notFound);
            }

            if (offer.ExpirationDate <= DateTimeOffset.UtcNow)
            {
                return (null, new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["CheckoutRecoveryOfferExpired"] },] });
            }

            // Bought from the site in the meantime (or granted one): the offer is for a first payment only.
            var hasSubscribed = await uow.GetRepository<UserSubscription>().AnyAsync(t => t.UserId == userId && t.Status == UserSubscriptionStatus.Active)
                || await uow.GetRepository<Payment>().AnyAsync(t => t.UserId == userId && t.Kind == PaymentKind.NewSubscription
                    && (t.Status == PaymentStatus.Paid || t.Status == PaymentStatus.Refunded));
            return hasSubscribed
                ? (null, new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["CheckoutRecoveryOfferNotAvailable"] },] })
                : (offer, default);
        }

        public async Task<ResultData<SubscriptionActionResultDto>> CancelSubscriptionAsync(long userId)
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
                        t.ExternalSubscriptionId,
                        t.CancelAtPeriodEnd,
                        t.ExpirationDate,
                        PlanTitle = t.SubscriptionPlan!.Title,
                        // The gateway never changes mid-subscription - any one linked Payment's Gateway is the
                        // subscription's own, avoiding a separate Gateway column on UserSubscription itself.
                        Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault(),
                    })
                    .FirstOrDefaultAsync();

                if (subscription is null)
                {
                    return new(OperationResult.NotFound) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                if (subscription.ExternalSubscriptionId is null)
                {
                    // A one-time/GamaTrain subscription was never going to renew - nothing for the user to
                    // cancel, it already stops at its own ExpirationDate by design.
                    return new(OperationResult.NotValid) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["SubscriptionNotRecurring"] },] };
                }

                if (subscription.CancelAtPeriodEnd)
                {
                    // Already requested - idempotent no-op, not an error, and nothing changed so no email.
                    return new(OperationResult.Succeeded) { Data = new() { Success = true } };
                }

                // Shouldn't happen - ExternalSubscriptionId is only ever set right after a Payment was recorded
                // for this same subscription - guarded rather than risking an NRE/wrong-provider lookup below.
                var provider = subscription.Gateway is null ? null : recurringGatewayFactory.Value.GetProvider(subscription.Gateway);
                if (provider is null)
                {
                    return new(OperationResult.Failed) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["GeneralError"], }] };
                }

                var cancelResult = await provider.CancelSubscriptionAsync(subscription.ExternalSubscriptionId);
                if (cancelResult.OperationResult is not OperationResult.Succeeded)
                {
                    // Don't set the local flag if the gateway call failed - stay consistent with Stripe's actual state.
                    return new(cancelResult.OperationResult) { Data = new() { Success = false }, Errors = cancelResult.Errors };
                }

                var localResult = await subscriptionQuotaService.Value.RequestCancellationAsync(subscription.Id);
                var emailNotification = localResult.OperationResult is OperationResult.Succeeded && subscription.ExpirationDate.HasValue
                    ? new SubscriptionEmailRequestDto
                    {
                        UserId = userId,
                        PlanTitle = subscription.PlanTitle ?? string.Empty,
                        ExpirationDate = subscription.ExpirationDate.Value,
                    }
                    : null;
                return new(localResult.OperationResult) { Data = new() { Success = localResult.Data, EmailNotification = emailNotification }, Errors = localResult.Errors };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = new() { Success = false }, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<SubscriptionSwitchResultDto>> SwitchSubscriptionPlanAsync([NotNull] SwitchSubscriptionPlanRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var subscription = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.UserId == requestDto.UserId && t.Status == UserSubscriptionStatus.Active)
                    .OrderByDescending(t => t.ExpirationDate)
                    .Select(t => new
                    {
                        t.Id,
                        t.ExternalSubscriptionId,
                        t.SubscriptionPlanId,
                        t.PricePaid,
                        t.Currency,
                        t.BillingInterval,
                        t.CancelAtPeriodEnd,
                        Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault(),
                    })
                    .FirstOrDefaultAsync();

                if (subscription is null)
                {
                    return new(OperationResult.NotFound) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                if (subscription.ExternalSubscriptionId is null)
                {
                    return new(OperationResult.NotValid) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["SubscriptionNotRecurring"] },] };
                }

                // Omitted BillingInterval keeps the subscription's current one - the original, still-default
                // behavior. When set, this is either a plan+interval switch in one call, or (targetPlanId ==
                // current SubscriptionPlanId) a bare interval move on the same plan - e.g. Monthly -> Annual for
                // the reason explained on the DTO: per-interval quota limits (since 2026-08-13) mean a bigger
                // interval can grant meaningfully more quota, not just a different price.
                var targetInterval = requestDto.BillingInterval ?? subscription.BillingInterval;

                if (requestDto.SubscriptionPlanId == subscription.SubscriptionPlanId && targetInterval == subscription.BillingInterval)
                {
                    return new(OperationResult.NotValid) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["SamePlanSwitchNotAllowed"] },] };
                }

                if (subscription.CancelAtPeriodEnd)
                {
                    // A pending cancellation must be reversed (me/resume) before switching - avoids compounding
                    // "switch to plan B, but also ending soon" into one ambiguous state.
                    return new(OperationResult.NotValid) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["SwitchNotAllowedWhileCancellationPending"] },] };
                }

                var targetPlan = await uow.GetRepository<SubscriptionPlan>().GetAsync(requestDto.SubscriptionPlanId);
                if (targetPlan is null)
                {
                    return new(OperationResult.NotFound) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["SubscriptionPlanNotFound"] },] };
                }

                if (!targetPlan.IsActive)
                {
                    return new(OperationResult.NotValid) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["PlanNotAvailable"] },] };
                }

                // Resolve the target plan's price at the target interval (== current interval unless the
                // caller asked to also move interval, above).
                var priceResult = await ResolvePriceAsync(new() { SubscriptionPlanId = requestDto.SubscriptionPlanId, BillingInterval = targetInterval });
                if (priceResult.OperationResult is not OperationResult.Succeeded)
                {
                    return new(priceResult.OperationResult) { Data = new() { Success = false }, Errors = priceResult.Errors };
                }

                if (priceResult.Data!.Currency != subscription.Currency)
                {
                    // Only matters once regional pricing goes live - not building unused cross-currency
                    // proration/credit logic now.
                    return new(OperationResult.NotValid) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["SwitchCurrencyMismatch"] },] };
                }

                var mapping = await uow.GetRepository<SubscriptionPlanGatewayMapping>()
                    .GetManyQueryable(t => t.SubscriptionPlanPriceId == priceResult.Data.Id && t.Gateway == subscription.Gateway)
                    .Select(t => new { t.ExternalPlanId })
                    .FirstOrDefaultAsync();
                if (mapping?.ExternalPlanId is null)
                {
                    return new(OperationResult.NotValid) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["RecurringGatewayMappingMissing"], }] };
                }

                // Equal price is treated as a downgrade - no additional payment is being taken, so there's no
                // forfeited-value reason to apply it immediately. A bigger interval's total price is always
                // numerically greater than a smaller one's for the same plan, so this same comparison already
                // classifies "move to a bigger interval" as immediate with no separate rule needed.
                var immediate = priceResult.Data.Price > subscription.PricePaid;

                // A move to a smaller interval (e.g. Annual -> Monthly) used to be rejected outright here
                // (IntervalDowngradeNotSupported) - reachable even for a plain plan downgrade that happened to
                // also request a smaller interval, which was live-reported as a bug (2026-08-19): the endpoint
                // is supposed to allow downgrades. Fixed by carrying the target interval through the same
                // deferred/schedule path a plan-only downgrade already uses (PendingSwitchBillingInterval,
                // applied together with the plan/price at the next RenewSubscriptionAsync boundary) - this
                // needed no refund/credit decision after all, since nothing is billed differently until then:
                // the subscription simply keeps its current plan/interval/price through the current period end,
                // exactly the "keep what you have until period end" deferral already used for a plan-only
                // downgrade. See docs/business/subscriptions.md, "Plan upgrade/downgrade with proration".

                var provider = subscription.Gateway is null ? null : recurringGatewayFactory.Value.GetProvider(subscription.Gateway);
                if (provider is null)
                {
                    return new(OperationResult.Failed) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["GeneralError"], }] };
                }

                // Real money moves synchronously on an immediate switch, since Stripe bills the prorated
                // difference right away - not something to do on the strength of a single click with no
                // visible amount. Deliberately checked ahead of the claim taken further below: a preview is a
                // pure read with nothing to protect against a concurrent duplicate. A deferred switch never
                // bills anything now, so it skips straight past this branch either way.
                if (immediate && !requestDto.Confirm)
                {
                    var previewResult = await provider.PreviewSwitchSubscriptionPlanAsync(subscription.ExternalSubscriptionId, mapping.ExternalPlanId);
                    return previewResult.OperationResult is not OperationResult.Succeeded
                        ? new(previewResult.OperationResult) { Data = new() { Success = false }, Errors = previewResult.Errors }
                        : new(OperationResult.Succeeded)
                        {
                            Data = new() { Success = false, RequiresConfirmation = true, PreviewAmount = previewResult.Data, PreviewCurrency = subscription.Currency },
                        };
                }

                // Claimed BEFORE the gateway call, not after - a second, concurrent request (double-click,
                // client retry after a perceived timeout) must never reach Stripe at all, since the upgrade
                // path bills immediately (ProrationBehavior = "always_invoice") and Stripe's own idempotency key
                // is regenerated fresh on every call, so it provides no protection against a genuine duplicate
                // request. Guarded conditional UPDATE, same concurrency-safety pattern as quota consumption -
                // affected == 0 means either a switch is already in flight or one just claimed the row a moment
                // ago; either way this request must not also call Stripe. Short TTL, not tied to completion, so
                // a failed attempt (network error, declined card) doesn't block the user from retrying forever.
                var now = DateTimeOffset.UtcNow;
                var lockClaimed = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == subscription.Id && t.Status == UserSubscriptionStatus.Active
                        && (t.SwitchLockedUntil == null || t.SwitchLockedUntil < now))
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.SwitchLockedUntil, now.AddSeconds(30)));
                if (lockClaimed == 0)
                {
                    return new(OperationResult.Duplicate) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["SwitchAlreadyInProgress"] },] };
                }

                var switchResult = await provider.SwitchSubscriptionPlanAsync(
                    subscription.ExternalSubscriptionId, mapping.ExternalPlanId, immediate,
                    requestDto.SubscriptionPlanId, priceResult.Data.Price, targetInterval);
                if (switchResult.OperationResult is not OperationResult.Succeeded)
                {
                    return new(switchResult.OperationResult) { Data = new() { Success = false }, Errors = switchResult.Errors };
                }

                // Found live in production (2026-09): the gateway call above can report success as soon as the
                // price change itself is accepted, before the immediate switch's own prorated charge actually
                // collects - applying the plan/quota upgrade unconditionally on that first success granted a
                // higher tier a user's card had declined paying for, with nothing to reverse it once the charge
                // kept failing. PaymentConfirmed is the real signal; a deferred switch never bills anything now
                // so it's always true there and this branch never triggers for it. If the charge is instead
                // still pending/declined here and later succeeds on one of Stripe's own retries,
                // PaymentService.HandlePlanChangeInvoicePaidAsync applies the plan/quota change itself at that
                // point - the target plan info passed to SwitchSubscriptionPlanAsync above is what lets that
                // later delivery still know what to apply, even though this request is about to return a
                // rejection.
                if (!switchResult.Data!.PaymentConfirmed)
                {
                    return new(OperationResult.NotValid) { Data = new() { Success = false, PaymentProcessing = switchResult.Data.PaymentProcessing, PaymentActionUrl = switchResult.Data.PaymentActionUrl }, Errors = [new() { Message = switchResult.Data.FailureReason ?? Localizer.Value["PlanSwitchPaymentNotConfirmed"] },] };
                }

                var localResult = immediate
                    ? await subscriptionQuotaService.Value.ApplyPlanSwitchAsync(subscription.Id, requestDto.SubscriptionPlanId, priceResult.Data.Price, targetInterval)
                    // Deferred can now carry an interval change too (e.g. an Annual -> Monthly downgrade) -
                    // targetInterval is passed through unconditionally; RenewSubscriptionAsync applies it
                    // together with the plan/price at the next renewal boundary.
                    : await subscriptionQuotaService.Value.RequestPlanSwitchAsync(subscription.Id, requestDto.SubscriptionPlanId, priceResult.Data.Price, targetInterval);

                // Immediate: effective right now. Deferred: effective once the current period's already-set
                // ExpirationDate is reached - re-read it fresh since the projection above predates this change.
                var effectiveDate = immediate
                    ? DateTimeOffset.UtcNow
                    : await uow.GetRepository<UserSubscription>().GetManyQueryable(t => t.Id == subscription.Id).Select(t => t.ExpirationDate).FirstOrDefaultAsync();

                var emailNotification = localResult.OperationResult is OperationResult.Succeeded && effectiveDate.HasValue
                    ? new SubscriptionEmailRequestDto
                    {
                        UserId = requestDto.UserId,
                        PlanTitle = targetPlan.Title ?? string.Empty,
                        ExpirationDate = effectiveDate.Value,
                    }
                    : null;

                return new(localResult.OperationResult)
                {
                    Data = new() { Success = localResult.Data, Immediate = immediate, EffectiveDate = effectiveDate, EmailNotification = emailNotification },
                    Errors = localResult.Errors,
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = new() { Success = false }, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<SubscriptionActionResultDto>> ResumeSubscriptionAsync(long userId)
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
                        t.ExternalSubscriptionId,
                        t.CancelAtPeriodEnd,
                        t.ExpirationDate,
                        PlanTitle = t.SubscriptionPlan!.Title,
                        Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault(),
                    })
                    .FirstOrDefaultAsync();

                if (subscription is null)
                {
                    return new(OperationResult.NotFound) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                if (subscription.ExternalSubscriptionId is null)
                {
                    return new(OperationResult.NotValid) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["SubscriptionNotRecurring"] },] };
                }

                if (!subscription.CancelAtPeriodEnd)
                {
                    // Nothing pending to reverse - idempotent no-op, not an error, and nothing changed so no email.
                    return new(OperationResult.Succeeded) { Data = new() { Success = true } };
                }

                var provider = subscription.Gateway is null ? null : recurringGatewayFactory.Value.GetProvider(subscription.Gateway);
                if (provider is null)
                {
                    return new(OperationResult.Failed) { Data = new() { Success = false }, Errors = [new() { Message = Localizer.Value["GeneralError"], }] };
                }

                var resumeResult = await provider.ResumeSubscriptionAsync(subscription.ExternalSubscriptionId);
                if (resumeResult.OperationResult is not OperationResult.Succeeded)
                {
                    return new(resumeResult.OperationResult) { Data = new() { Success = false }, Errors = resumeResult.Errors };
                }

                var localResult = await subscriptionQuotaService.Value.ResumeSubscriptionAsync(subscription.Id);
                var emailNotification = localResult.OperationResult is OperationResult.Succeeded && subscription.ExpirationDate.HasValue
                    ? new SubscriptionEmailRequestDto
                    {
                        UserId = userId,
                        PlanTitle = subscription.PlanTitle ?? string.Empty,
                        ExpirationDate = subscription.ExpirationDate.Value,
                    }
                    : null;
                return new(localResult.OperationResult) { Data = new() { Success = localResult.Data, EmailNotification = emailNotification }, Errors = localResult.Errors };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = new() { Success = false }, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task SendSubscriptionCancelledEmailAsync([NotNull] SubscriptionEmailRequestDto requestDto)
        {
            var template = (await applicationSettingsService.Value.GetSettingAsync<string?>(nameof(ApplicationSettingsDto.SubscriptionCancelledEmailTemplate))).Data;
            await SendSubscriptionEmailAsync(requestDto, template, "Gamatrain Subscription - Cancellation Scheduled");
        }

        public async Task SendSubscriptionResumedEmailAsync([NotNull] SubscriptionEmailRequestDto requestDto)
        {
            var template = (await applicationSettingsService.Value.GetSettingAsync<string?>(nameof(ApplicationSettingsDto.SubscriptionResumedEmailTemplate))).Data;
            await SendSubscriptionEmailAsync(requestDto, template, "Gamatrain Subscription - Resumed");
        }

        public async Task SendSubscriptionSwitchedEmailAsync([NotNull] SubscriptionEmailRequestDto requestDto)
        {
            var template = (await applicationSettingsService.Value.GetSettingAsync<string?>(nameof(ApplicationSettingsDto.SubscriptionSwitchedEmailTemplate))).Data;
            await SendSubscriptionEmailAsync(requestDto, template, "Gamatrain Subscription - Plan Changed");
        }

        public async Task SendSubscriptionRefundedEmailAsync([NotNull] SubscriptionRefundEmailRequestDto requestDto)
        {
            var template = (await applicationSettingsService.Value.GetSettingAsync<string?>(nameof(ApplicationSettingsDto.SubscriptionRefundedEmailTemplate))).Data?
                .Replace("[AMOUNT]", requestDto.Amount, StringComparison.OrdinalIgnoreCase)
                .Replace("[SUBSCRIPTION_NOTE]", requestDto.SubscriptionNote, StringComparison.OrdinalIgnoreCase);
            await SendSubscriptionEmailAsync(new()
            {
                UserId = requestDto.UserId,
                PlanTitle = requestDto.PlanTitle,
                ExpirationDate = DateTimeOffset.UtcNow,
            }, template, "Gamatrain Subscription - Refund Issued");
        }

        private async Task SendSubscriptionEmailAsync(SubscriptionEmailRequestDto requestDto, string? template, string subject)
        {
            var user = await identityService.Value.GetUserAsync(new IdEqualsSpecification<ApplicationUser, long>(requestDto.UserId));
            if (user.Data is null)
            {
                // Best-effort notification - the cancel/resume action itself already succeeded and isn't
                // rolled back for a missing/failed email.
                return;
            }

            var name = $"{user.Data.FirstName} {user.Data.LastName}".Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = "Dear User";
            }

            template = template?
                .Replace("[RECEIVER_NAME]", name, StringComparison.OrdinalIgnoreCase)
                .Replace("[PLAN_TITLE]", requestDto.PlanTitle, StringComparison.OrdinalIgnoreCase)
                .Replace("[DATE]", requestDto.ExpirationDate.ToString(), StringComparison.OrdinalIgnoreCase);
            if (template is null || user.Data.Email is null)
            {
                return;
            }

            _ = await emailService.Value.SendEmailAsync(new()
            {
                Subject = subject,
                Body = template,
                EmailAddresses = [user.Data.Email],
                From = emailService.Value.GetNoReplyEmail(),
            });
        }

        public async Task<ResultData<ListDataSource<AdminUserSubscriptionDto>>> GetUserSubscriptionsAsync(ListRequestDto<UserSubscription>? requestDto = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<UserSubscription>().GetManyQueryable(requestDto?.Specification).FilterListAsync(requestDto?.PagingDto);
                // Inlined (not a helper method call) so EF Core can translate the whole projection - including
                // the User/SubscriptionPlan/Payments navigations - into one SQL query with joins. A method-call
                // Select isn't translatable, so EF would instead fetch bare entities with unloaded navigations
                // and invoke the method client-side per row, NREing on every one of those null navigations.
                var lst = await result.List.Select(t => new AdminUserSubscriptionDto
                {
                    Id = t.Id,
                    UserId = t.UserId,
                    UserEmail = t.User!.Email,
                    SubscriptionPlanId = t.SubscriptionPlanId,
                    PlanTitle = t.SubscriptionPlan!.Title,
                    Status = t.Status,
                    CreationDate = t.CreationDate,
                    StartDate = t.StartDate,
                    ExpirationDate = t.ExpirationDate,
                    PricePaid = t.PricePaid,
                    Currency = t.Currency,
                    BillingInterval = t.BillingInterval,
                    // Fixed 2026-09-14, live-reported (visible in Admin): a cancelled-but-not-yet-expired
                    // subscription (CancelAtPeriodEnd, still Active/usable until ExpirationDate) kept reporting
                    // AutoRenews=true - this used to be purely "is this gateway-backed at all", predating
                    // CancelAtPeriodEnd and never revisited when that feature was added.
                    AutoRenews = t.ExternalSubscriptionId != null && !t.CancelAtPeriodEnd,
                    CancelAtPeriodEnd = t.CancelAtPeriodEnd,
                    PendingSwitchPlanId = t.PendingSwitchSubscriptionPlanId,
                    PendingSwitchPlanTitle = t.PendingSwitchSubscriptionPlan!.Title,
                    PendingSwitchBillingInterval = t.PendingSwitchBillingInterval,
                    LastPaymentFailedDate = t.LastPaymentFailedDate,
                    ExternalSubscriptionId = t.ExternalSubscriptionId,
                    Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault(),
                }).ToListAsync();

                return new(OperationResult.Succeeded) { Data = new() { List = lst, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<ListDataSource<UserSubscriptionHistoryDto>>> GetUserSubscriptionHistoryAsync(long userId, PagingDto? pagingDto = null)
        {
            try
            {
                var specification = new UserIdEqualsSpecification<UserSubscription, long>(userId)
                    .And(new UserSubscriptionStatusEqualsSpecification(UserSubscriptionStatus.Expired)
                        .Or(new UserSubscriptionStatusEqualsSpecification(UserSubscriptionStatus.Cancelled)));

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<UserSubscription>().GetManyQueryable(specification).FilterListAsync(pagingDto);
                var lst = await result.List.Select(t => new UserSubscriptionHistoryDto
                {
                    Id = t.Id,
                    SubscriptionPlanId = t.SubscriptionPlanId,
                    PlanTitle = t.SubscriptionPlan!.Title,
                    Status = t.Status,
                    CreationDate = t.CreationDate,
                    StartDate = t.StartDate,
                    ExpirationDate = t.ExpirationDate,
                    PricePaid = t.PricePaid,
                    Currency = t.Currency,
                    BillingInterval = t.BillingInterval,
                    AutoRenews = t.ExternalSubscriptionId != null,
                    LastPaymentFailedDate = t.LastPaymentFailedDate,
                }).ToListAsync();

                return new(OperationResult.Succeeded) { Data = new() { List = lst, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<AdminUserSubscriptionDto>> GetUserSubscriptionAsync([NotNull] ISpecification<UserSubscription> specification)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var subscription = await uow.GetRepository<UserSubscription>().GetManyQueryable(specification).Select(t => new AdminUserSubscriptionDto
                {
                    Id = t.Id,
                    UserId = t.UserId,
                    UserEmail = t.User!.Email,
                    SubscriptionPlanId = t.SubscriptionPlanId,
                    PlanTitle = t.SubscriptionPlan!.Title,
                    Status = t.Status,
                    CreationDate = t.CreationDate,
                    StartDate = t.StartDate,
                    ExpirationDate = t.ExpirationDate,
                    PricePaid = t.PricePaid,
                    Currency = t.Currency,
                    BillingInterval = t.BillingInterval,
                    // Fixed 2026-09-14, live-reported (visible in Admin): a cancelled-but-not-yet-expired
                    // subscription (CancelAtPeriodEnd, still Active/usable until ExpirationDate) kept reporting
                    // AutoRenews=true - this used to be purely "is this gateway-backed at all", predating
                    // CancelAtPeriodEnd and never revisited when that feature was added.
                    AutoRenews = t.ExternalSubscriptionId != null && !t.CancelAtPeriodEnd,
                    CancelAtPeriodEnd = t.CancelAtPeriodEnd,
                    PendingSwitchPlanId = t.PendingSwitchSubscriptionPlanId,
                    PendingSwitchPlanTitle = t.PendingSwitchSubscriptionPlan!.Title,
                    PendingSwitchBillingInterval = t.PendingSwitchBillingInterval,
                    LastPaymentFailedDate = t.LastPaymentFailedDate,
                    ExternalSubscriptionId = t.ExternalSubscriptionId,
                    Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault(),
                }).FirstOrDefaultAsync();

                if (subscription is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                // Only fetched for this single-subscription detail call, not the paged list - needs its own
                // query per subscription, so doing it for every row of a paged list would be wasteful.
                subscription.FeatureGroups = await uow.GetRepository<UserSubscriptionQuota>()
                    .GetManyQueryable(q => q.UserSubscriptionId == subscription.Id)
                    .Select(q => new SubscriptionQuotaStatusDto
                    {
                        Limit = q.Limit,
                        Used = q.Used,
                        Remaining = q.Limit == null ? null : Math.Max(0, q.Limit.Value - q.Used),
                        Description = q.Description,
                        Features = q.Features.Select(f => new PlanFeatureDto
                        {
                            FeatureId = f.FeatureId,
                            FeatureCode = f.Feature!.Code,
                            FeatureName = f.Feature.Name,
                        }).ToList(),
                    })
                    .ToListAsync();

                return new(OperationResult.Succeeded) { Data = subscription };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<long>> GrantSubscriptionAsync([NotNull] GrantUserSubscriptionRequestDto requestDto) => await subscriptionQuotaService.Value.GrantSubscriptionAsync(requestDto);

        public async Task<ResultData<bool>> RevokeUserSubscriptionAsync(long userSubscriptionId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var subscription = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId)
                    .Select(t => new
                    {
                        t.ExternalSubscriptionId,
                        Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault(),
                    })
                    .FirstOrDefaultAsync();

                if (subscription is null)
                {
                    return new(OperationResult.NotFound) { Data = false, Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                // Recurring subscription - tell the gateway to stop billing immediately before flipping local
                // state, same "gateway first, then local" order CancelSubscriptionAsync (self-service) uses.
                if (subscription.ExternalSubscriptionId is not null)
                {
                    var provider = subscription.Gateway is null ? null : recurringGatewayFactory.Value.GetProvider(subscription.Gateway);
                    if (provider is null)
                    {
                        return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = Localizer.Value["GeneralError"], }] };
                    }

                    var terminateResult = await provider.TerminateSubscriptionAsync(subscription.ExternalSubscriptionId);
                    if (terminateResult.OperationResult is not OperationResult.Succeeded)
                    {
                        return new(terminateResult.OperationResult) { Data = false, Errors = terminateResult.Errors };
                    }
                }

                var localResult = await subscriptionQuotaService.Value.CancelSubscriptionAsync(userSubscriptionId);
                return new(localResult.OperationResult) { Data = localResult.Data, Errors = localResult.Errors };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> ExtendUserSubscriptionAsync(long userSubscriptionId, int days) => await subscriptionQuotaService.Value.ExtendSubscriptionAsync(userSubscriptionId, days);

        public async Task<ResultData<SyncPlanFeaturesResponseDto>> SyncPlanFeaturesAsync(long subscriptionPlanId, long adminUserId, string? twoFactorCode)
        {
            // Step-up check first: this touches every active subscriber on the plan.
            var check = await twoFactorService.Value.VerifyCodeAsync(adminUserId, twoFactorCode);
            return check.OperationResult is not OperationResult.Succeeded
                ? new(check.OperationResult) { Errors = check.Errors }
                : await subscriptionQuotaService.Value.SyncPlanFeaturesAsync(subscriptionPlanId);
        }

        public async Task<ResultData<ResyncSubscriptionResponseDto>> ResyncUserSubscriptionAsync(long userSubscriptionId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var subscription = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId)
                    .Select(t => new
                    {
                        t.ExternalSubscriptionId,
                        Gateway = t.Payments.Select(p => p.Gateway).FirstOrDefault(),
                    })
                    .FirstOrDefaultAsync();

                if (subscription is null)
                {
                    return new(OperationResult.NotFound) { Data = new() { Synced = false }, Errors = [new() { Message = Localizer.Value["UserSubscriptionNotFound"] },] };
                }

                if (subscription.ExternalSubscriptionId is null)
                {
                    // Nothing to ask a gateway about - use ExtendUserSubscriptionAsync instead.
                    return new(OperationResult.NotValid) { Data = new() { Synced = false }, Errors = [new() { Message = Localizer.Value["SubscriptionNotRecurring"] },] };
                }

                var provider = subscription.Gateway is null ? null : recurringGatewayFactory.Value.GetProvider(subscription.Gateway);
                if (provider is null)
                {
                    return new(OperationResult.Failed) { Data = new() { Synced = false }, Errors = [new() { Message = Localizer.Value["GeneralError"], }] };
                }

                var status = await provider.GetSubscriptionStatusAsync(subscription.ExternalSubscriptionId);
                if (status.OperationResult is not OperationResult.Succeeded || status.Data is null)
                {
                    return new(status.OperationResult) { Data = new() { Synced = false }, Errors = status.Errors };
                }

                if (!status.Data.IsActive || status.Data.CurrentPeriodEnd is not { } periodEnd || periodEnd <= DateTimeOffset.UtcNow)
                {
                    // The gateway itself doesn't confirm a healthy, still-in-progress period - nothing to sync
                    // to. Not an error: GatewayStatus tells the admin exactly why, so they can decide whether to
                    // follow up with RevokeUserSubscriptionAsync instead, without a separate gateway lookup.
                    return new(OperationResult.Succeeded) { Data = new() { Synced = false, GatewayStatus = status.Data.Status } };
                }

                var syncResult = await subscriptionQuotaService.Value.SyncExpirationFromGatewayAsync(userSubscriptionId, periodEnd, status.Data.LatestInvoiceId, status.Data.LatestInvoiceIsRenewal, status.Data.LatestInvoiceIsPaid, status.Data.LatestInvoiceAmountPaid);
                return new(syncResult.OperationResult)
                {
                    Data = new() { Synced = syncResult.Data, NewExpirationDate = syncResult.Data ? periodEnd : null, GatewayStatus = status.Data.Status },
                    Errors = syncResult.Errors,
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = new() { Synced = false }, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<ListDataSource<SubscriptionUsageEventDto>>> GetUsageHistoryAsync(ListRequestDto<SubscriptionQuotaConsumptionLog>? requestDto = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<SubscriptionQuotaConsumptionLog>().GetManyQueryable(requestDto?.Specification).FilterListAsync(requestDto?.PagingDto);
                // Inlined (not a helper method) so EF Core can translate the whole projection - including the
                // UserSubscription/User/SubscriptionPlan/Feature navigations - into one SQL query with joins.
                var lst = await result.List.Select(t => new SubscriptionUsageEventDto
                {
                    Id = t.Id,
                    UserId = t.UserId,
                    UserEmail = t.UserSubscription!.User!.Email,
                    UserSubscriptionId = t.UserSubscriptionId,
                    SubscriptionPlanId = t.UserSubscription.SubscriptionPlanId,
                    PlanTitle = t.UserSubscription.SubscriptionPlan!.Title,
                    FeatureId = t.FeatureId,
                    FeatureCode = t.Feature!.Code,
                    FeatureName = t.Feature.Name,
                    Amount = t.Amount,
                    IdentifierId = t.IdentifierId,
                    RefundOfLogId = t.RefundOfLogId,
                    RefundLogId = t.RefundLog != null ? t.RefundLog.Id : null,
                    CreationDate = t.CreationDate,
                }).ToListAsync();

                return new(OperationResult.Succeeded) { Data = new() { List = lst, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<IEnumerable<SubscriptionUsageAggregateDto>>> GetUsageAggregateAsync([NotNull] GetUsageAggregateRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var lst = await uow.GetRepository<SubscriptionQuotaConsumptionLog>()
                    .GetManyQueryable(t => t.CreationDate >= requestDto.FromDate && t.CreationDate <= requestDto.ToDate
                        && (requestDto.UserId == null || t.UserId == requestDto.UserId))
                    .GroupBy(t => new { t.FeatureId, t.Feature!.Code, t.Feature.Name })
                    .Select(g => new SubscriptionUsageAggregateDto
                    {
                        FeatureId = g.Key.FeatureId,
                        FeatureCode = g.Key.Code,
                        FeatureName = g.Key.Name,
                        TotalAmount = g.Sum(t => t.Amount),
                        EventCount = g.Count(),
                        RefundCount = g.Count(t => t.Amount < 0),
                        DistinctUserCount = g.Select(t => t.UserId).Distinct().Count(),
                    })
                    .OrderByDescending(t => t.TotalAmount)
                    .ToListAsync();

                return new(OperationResult.Succeeded) { Data = lst };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<int>> RefundUsageEventAsync(long logId, long adminUserId, string? twoFactorCode)
        {
            try
            {
                // Step-up check first: this gives quota back to a user.
                var check = await twoFactorService.Value.VerifyCodeAsync(adminUserId, twoFactorCode);
                if (check.OperationResult is not OperationResult.Succeeded)
                {
                    return new(check.OperationResult) { Errors = check.Errors };
                }

                var now = DateTimeOffset.UtcNow;
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var log = await uow.GetRepository<SubscriptionQuotaConsumptionLog>()
                    .GetManyQueryable(t => t.Id == logId)
                    .Select(t => new
                    {
                        t.UserId,
                        t.UserSubscriptionId,
                        FeatureCode = t.Feature!.Code,
                        t.Amount,
                        t.IdentifierId,
                        IsRefund = t.RefundOfLogId != null,
                        AlreadyRefunded = t.RefundLog != null,
                        SubscriptionActive = t.UserSubscription!.Status == UserSubscriptionStatus.Active && t.UserSubscription.ExpirationDate > now,
                    })
                    .FirstOrDefaultAsync();

                if (log?.FeatureCode is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["UsageEventNotFound"] },] };
                }

                if (log.Amount <= 0 || log.IsRefund)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["UsageEventNotRefundable"] },] };
                }

                if (log.AlreadyRefunded)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["UsageEventAlreadyRefunded"] },] };
                }

                // Quota credited to an expired or cancelled subscription can never be used.
                if (!log.SubscriptionActive)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["UsageEventSubscriptionNotActive"] },] };
                }

                var result = await subscriptionQuotaService.Value.RefundQuotaAsync(new()
                {
                    UserId = log.UserId,
                    UserSubscriptionId = log.UserSubscriptionId,
                    FeatureCode = log.FeatureCode,
                    Amount = log.Amount,
                    IdentifierId = log.IdentifierId,
                    RefundOfLogId = logId,
                    RefundedByUserId = adminUserId,
                });
                if (result.OperationResult is not OperationResult.Succeeded)
                {
                    return new(result.OperationResult) { Errors = result.Errors };
                }

                // The bucket was re-created by a plan switch, or its Used is already 0 (reset by a renewal).
                return result.Data > 0
                    ? new(OperationResult.Succeeded) { Data = result.Data }
                    : new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["UsageEventNothingToRefund"] },] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// Whether a payment still pays for a running period. Payments don't store theirs, so it is the subscription's
        /// interval from the payment's date, cut short by the next renewal (a plan switch is paid within a period).
        /// </summary>
        private static bool InCurrentPeriod(DateTimeOffset paidAt, BillingInterval interval, bool laterPeriodStarted) =>
            !laterPeriodStarted && interval.CalculateEndDate(paidAt) > DateTimeOffset.UtcNow;

        public async Task<ResultData<IReadOnlyList<SubscriptionPaymentDto>>> GetSubscriptionPaymentsAsync(long userSubscriptionId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var payments = await uow.GetRepository<Payment>()
                    .GetManyQueryable(t => t.UserSubscriptionId == userSubscriptionId && t.Amount > 0
                        && (t.Status == PaymentStatus.Paid || t.Status == PaymentStatus.Refunded))
                    .OrderByDescending(t => t.CreationDate)
                    .Select(t => new
                    {
                        t.Id,
                        t.Amount,
                        t.Currency,
                        t.Status,
                        t.Kind,
                        Date = t.VerifyDate ?? t.CreationDate,
                        t.Gateway,
                        t.TransactionId,
                        t.RefundedAmount,
                        t.RefundDate,
                        t.UserSubscription!.BillingInterval,
                    })
                    .ToListAsync();

                return new(OperationResult.Succeeded)
                {
                    Data =
                    [
                        .. payments.Where(t => InCurrentPeriod(t.Date, t.BillingInterval, LaterPeriodStarted(t.Date))).Select(t => new SubscriptionPaymentDto
                        {
                            Id = t.Id,
                            Amount = t.Amount,
                            Currency = t.Currency,
                            Status = t.Status,
                            Kind = t.Kind,
                            Date = t.Date,
                            RefundedAmount = t.RefundedAmount,
                            RefundDate = t.RefundDate,
                            Refundable = t.Status == PaymentStatus.Paid && t.TransactionId is not null && recurringGatewayFactory.Value.GetProvider(t.Gateway) is not null,
                        }),
                    ],
                };

                bool LaterPeriodStarted(DateTimeOffset date) => payments.Exists(p => p.Date > date && p.Kind != PaymentKind.PlanSwitch);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<RefundSubscriptionPaymentResultDto>> RefundSubscriptionPaymentAsync([NotNull] RefundSubscriptionPaymentRequestDto requestDto)
        {
            try
            {
                // Step-up check first: this sends money back.
                var check = await twoFactorService.Value.VerifyCodeAsync(requestDto.AdminUserId, requestDto.TwoFactorCode);
                if (check.OperationResult is not OperationResult.Succeeded)
                {
                    return new(check.OperationResult) { Errors = check.Errors };
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var payments = uow.GetRepository<Payment>();
                var payment = await payments
                    .GetManyQueryable(t => t.Id == requestDto.PaymentId && t.UserSubscriptionId == requestDto.UserSubscriptionId)
                    .Select(t => new
                    {
                        t.UserId,
                        t.Amount,
                        t.Currency,
                        t.Status,
                        t.Gateway,
                        t.TransactionId,
                        Date = t.VerifyDate ?? t.CreationDate,
                        t.UserSubscription!.BillingInterval,
                        SubscriptionStatus = t.UserSubscription!.Status,
                        t.UserSubscription.CancelAtPeriodEnd,
                        t.UserSubscription.ExpirationDate,
                        AutoRenews = t.UserSubscription.ExternalSubscriptionId != null,
                        PlanTitle = t.UserSubscription.SubscriptionPlan!.Title,
                    })
                    .FirstOrDefaultAsync();
                if (payment is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["PaymentNotFound"] },] };
                }

                if (payment.Status == PaymentStatus.Refunded)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["PaymentAlreadyRefunded"] },] };
                }

                var provider = recurringGatewayFactory.Value.GetProvider(payment.Gateway);
                if (payment.Status != PaymentStatus.Paid || payment.Amount <= 0 || payment.TransactionId is null || provider is null)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["PaymentNotRefundable"] },] };
                }

                // Only what was paid for the current period: an earlier month was already used.
                var laterPeriodStarted = await payments.GetManyQueryable(t => t.UserSubscriptionId == requestDto.UserSubscriptionId && t.Amount > 0
                        && (t.Status == PaymentStatus.Paid || t.Status == PaymentStatus.Refunded)
                        && (t.VerifyDate ?? t.CreationDate) > payment.Date && (t.Kind == null || t.Kind != PaymentKind.PlanSwitch))
                    .AnyAsync();
                if (!InCurrentPeriod(payment.Date, payment.BillingInterval, laterPeriodStarted))
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["PaymentPeriodEnded"] },] };
                }

                // Money first: it is the step that can be refused (a dispute, no balance), and then nothing has changed.
                // If saving fails after it, the payment is still Paid here, and trying again finds the gateway's refund.
                var refund = await provider.RefundPaymentAsync(requestDto.PaymentId, payment.TransactionId);
                if (refund.OperationResult is not OperationResult.Succeeded || refund.Data is null)
                {
                    return new(refund.OperationResult) { Errors = refund.Errors };
                }

                var now = DateTimeOffset.UtcNow;
                var refunded = await payments.GetManyQueryable(t => t.Id == requestDto.PaymentId, tracking: true).FirstAsync();
                var firstRecorded = refunded.Status == PaymentStatus.Paid;
                refunded.Status = PaymentStatus.Refunded;
                refunded.RefundedAmount = refund.Data.Amount;
                refunded.RefundDate = now;
                refunded.RefundTransactionId = refund.Data.RefundTransactionId;
                refunded.RefundedByUserId = requestDto.AdminUserId;
                _ = await uow.SaveChangesAsync();

                var active = payment.SubscriptionStatus == UserSubscriptionStatus.Active && payment.ExpirationDate > now;
                var cancelFailed = false;
                if (active && requestDto.CancelSubscription)
                {
                    cancelFailed = (await RevokeUserSubscriptionAsync(requestDto.UserSubscriptionId)).OperationResult is not OperationResult.Succeeded;
                    active = cancelFailed;
                }

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        RefundedAmount = refund.Data.Amount,
                        SubscriptionCancelled = !active,
                        // Two requests at once are one refund at the gateway: only the one that records it sends the email.
                        EmailNotification = !firstRecorded ? null : new()
                        {
                            UserId = payment.UserId,
                            PlanTitle = payment.PlanTitle ?? string.Empty,
                            Amount = string.Create(CultureInfo.InvariantCulture, $"{refund.Data.Amount:0.00} {payment.Currency.Name}"),
                            SubscriptionNote = SubscriptionNote(),
                        },
                    },
                };

                string SubscriptionNote()
                {
                    var date = payment.ExpirationDate?.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
                    return (active, cancelFailed, renews: payment.AutoRenews && !payment.CancelAtPeriodEnd) switch
                    {
                        (false, _, _) => "Your subscription has ended, and you won't be charged for it again.",
                        // The cancellation failed; an admin still has to end it, so say no more than what is true now.
                        (true, true, _) => "Your subscription is still active for now.",
                        (true, false, true) => $"Your subscription is still active and renews on {date}.",
                        (true, false, false) => $"Your subscription stays active until {date} and won't renew.",
                    };
                }
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }
    }
}
