namespace GamaEdtech.Test.Application
{
    using System.Diagnostics.CodeAnalysis;
    using System.Reflection;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// A Google Play purchase grants its plan once, to the account that sent its token, and is acknowledged to Google only
    /// after that. Google refunds what isn't acknowledged in 3 days, which is how a second subscription is turned away.
    /// </summary>
    public sealed class GooglePlayPurchaseServiceTests : IDisposable
    {
        private const long UserId = 10;
        private const long OtherUserId = 11;
        private const long PlanId = 1;
        private const string ProductId = "gamatrain_pro";
        private const string BasePlanId = "monthly";
        private const string Token = "play-token-1";
        private const string OrderId = "GPA.1111-2222-3333-44444";

        private readonly ExamAnalysisServiceTests.TestApplicationDBContext context;
        private readonly ServiceProvider serviceProvider;
        private readonly FakeStore store = new();
        private readonly ISubscriptionQuotaService quota;

        public GooglePlayPurchaseServiceTests()
        {
            Environment.SetEnvironmentVariable("Test", "True");

            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EnableAudit"] = bool.FalseString,
            }).Build());
            _ = services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            _ = services.AddSingleton<ExamAnalysisServiceTests.TestApplicationDBContext>();
            _ = services.AddSingleton<IEntityContext>(provider => provider.GetRequiredService<ExamAnalysisServiceTests.TestApplicationDBContext>());
            _ = services.AddTransient(typeof(IRepository<,>), typeof(GenericEntityRepository<,>));
            _ = services.AddSingleton<IUnitOfWorkProvider, UnitOfWorkProvider>();

            serviceProvider = services.BuildServiceProvider();
            context = serviceProvider.GetRequiredService<ExamAnalysisServiceTests.TestApplicationDBContext>();

            // The in-memory database can't run the bulk update activation uses: the fake activates the row itself.
            quota = DispatchProxy.Create<ISubscriptionQuotaService, QuotaProxy>();
            ((QuotaProxy)(object)quota).Activate = request =>
            {
                var row = context.Set<UserSubscription>().Single(t => t.Id == request.UserSubscriptionId);
                row.Status = UserSubscriptionStatus.Active;
                row.ExternalSubscriptionId = request.ExternalSubscriptionId;
                row.ExpirationDate = request.ExpirationDate;
                _ = context.SaveChanges();
            };
        }

        private QuotaProxy QuotaCalls => (QuotaProxy)(object)quota;

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public async Task APaidPurchaseGrantsItsPlanThenIsAcknowledged()
        {
            await SeedPlanAsync();

            var result = await CreateService().ConfirmPurchaseAsync(Request());

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.True(result.Data!.Acknowledged);
            Assert.False(result.Data.AlreadyConfirmed);
            var subscription = Assert.Single(context.Set<UserSubscription>());
            Assert.Equal(UserSubscriptionStatus.Active, subscription.Status);
            Assert.Equal(Token, subscription.ExternalSubscriptionId);
            Assert.Equal(store.Purchase.ExpiryTime, subscription.ExpirationDate);
            Assert.Equal(9.99m, subscription.PricePaid);
            Assert.Equal(BillingInterval.Monthly, subscription.BillingInterval);
            var payment = Assert.Single(context.Set<Payment>());
            Assert.Equal(PaymentGateway.GooglePlay, payment.Gateway);
            Assert.Equal(PaymentStatus.Paid, payment.Status);
            Assert.Equal(OrderId, payment.TransactionId);
            Assert.Equal(subscription.Id, payment.UserSubscriptionId);
            Assert.Equal(1, store.Acknowledgements);
        }

        [Fact]
        public async Task ALicenseTestersPurchaseIsNotRevenue()
        {
            await SeedPlanAsync();
            store.Purchase.TestPurchase = true;

            _ = await CreateService().ConfirmPurchaseAsync(Request());

            var payment = Assert.Single(context.Set<Payment>());
            Assert.Equal(0m, payment.Amount);
            Assert.Equal(0m, payment.BaseCurrencyAmount);
            Assert.Equal(UserSubscriptionStatus.Active, Assert.Single(context.Set<UserSubscription>()).Status);
        }

        [Fact]
        public async Task TheSameTokenAgainGrantsNothingNew()
        {
            await SeedPlanAsync();
            var service = CreateService();
            _ = await service.ConfirmPurchaseAsync(Request());
            store.Purchase.Acknowledged = true;

            var again = await service.ConfirmPurchaseAsync(Request());

            Assert.Equal(OperationResult.Succeeded, again.OperationResult);
            Assert.True(again.Data!.AlreadyConfirmed);
            _ = Assert.Single(context.Set<UserSubscription>());
            _ = Assert.Single(context.Set<Payment>());
            Assert.Equal(1, QuotaCalls.Activations);
            Assert.Equal(1, store.Acknowledgements);
        }

        [Fact]
        public async Task AnAcknowledgementThatFailedIsRetriedOnTheNextCall()
        {
            await SeedPlanAsync();
            store.AcknowledgeFails = true;
            var service = CreateService();

            var first = await service.ConfirmPurchaseAsync(Request());
            store.AcknowledgeFails = false;
            var second = await service.ConfirmPurchaseAsync(Request());

            Assert.False(first.Data!.Acknowledged);
            Assert.True(second.Data!.Acknowledged);
            Assert.Equal(1, QuotaCalls.Activations);
        }

        [Fact]
        public async Task AnotherAccountCannotUseTheToken()
        {
            await SeedPlanAsync();
            _ = await CreateService().ConfirmPurchaseAsync(Request());

            var stolen = await CreateService().ConfirmPurchaseAsync(Request(OtherUserId));

            Assert.Equal(OperationResult.NotValid, stolen.OperationResult);
            Assert.Equal("GooglePlayPurchaseOfAnotherAccount", stolen.Errors!.Single().Message);
            _ = Assert.Single(context.Set<UserSubscription>());
        }

        [Fact]
        public async Task ASecondSubscriptionIsLeftUnacknowledgedSoGoogleRefundsIt()
        {
            await SeedPlanAsync();
            _ = context.Set<UserSubscription>().Add(new()
            {
                Id = 50,
                UserId = UserId,
                SubscriptionPlanId = PlanId,
                Status = UserSubscriptionStatus.Active,
                CreationDate = DateTimeOffset.UtcNow,
                Currency = Currency.USD,
                BillingInterval = BillingInterval.Monthly,
                ExternalSubscriptionId = "sub_stripe",
            });
            _ = await context.SaveChangesAsync();

            var result = await CreateService().ConfirmPurchaseAsync(Request());

            Assert.Equal(OperationResult.Duplicate, result.OperationResult);
            Assert.Equal(0, store.Acknowledgements);
            Assert.Empty(context.Set<Payment>());
            Assert.Equal(0, QuotaCalls.Activations);
        }

        [Fact]
        public async Task APlanChangeMadeInGooglePlayReplacesTheOldPlaySubscription()
        {
            await SeedPlanAsync();
            _ = context.Set<UserSubscription>().Add(new()
            {
                Id = 50,
                UserId = UserId,
                SubscriptionPlanId = PlanId,
                Status = UserSubscriptionStatus.Active,
                CreationDate = DateTimeOffset.UtcNow,
                Currency = Currency.USD,
                BillingInterval = BillingInterval.Monthly,
                ExternalSubscriptionId = "old-play-token",
            });
            _ = await context.SaveChangesAsync();
            store.Purchase.LinkedPurchaseToken = "old-play-token";

            var result = await CreateService().ConfirmPurchaseAsync(Request());

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal(UserSubscriptionStatus.Cancelled, context.Set<UserSubscription>().Single(t => t.Id == 50).Status);
            Assert.Equal(1, QuotaCalls.Activations);
            Assert.Equal(1, store.Acknowledgements);
        }

        [Theory]
        [InlineData(StoreSubscriptionState.Pending, "GooglePlayPaymentPending")]
        [InlineData(StoreSubscriptionState.Expired, "GooglePlayPurchaseNotActive")]
        [InlineData(StoreSubscriptionState.OnHold, "GooglePlayPurchaseNotActive")]
        public async Task AnUnpaidPurchaseGrantsNothing(StoreSubscriptionState state, string message)
        {
            await SeedPlanAsync();
            store.Purchase.State = state;

            var result = await CreateService().ConfirmPurchaseAsync(Request());

            Assert.Equal(OperationResult.NotValid, result.OperationResult);
            Assert.Equal(message, result.Errors!.Single().Message);
            Assert.Empty(context.Set<UserSubscription>());
            Assert.Equal(0, store.Acknowledgements);
        }

        [Fact]
        public async Task ATokenForAnotherProductIsRefused()
        {
            await SeedPlanAsync();

            var result = await CreateService().ConfirmPurchaseAsync(new() { UserId = UserId, ProductId = "something_else", PurchaseToken = Token });

            Assert.Equal("GooglePlayProductMismatch", result.Errors!.Single().Message);
            Assert.Empty(context.Set<UserSubscription>());
        }

        [Fact]
        public async Task AProductWithNoMappingGrantsNothing()
        {
            await SeedPlanAsync();
            store.Purchase.BasePlanId = "weekly";

            var result = await CreateService().ConfirmPurchaseAsync(Request());

            Assert.Equal("RecurringGatewayMappingMissing", result.Errors!.Single().Message);
            Assert.Empty(context.Set<UserSubscription>());
            Assert.Equal(0, store.Acknowledgements);
        }

        private static ConfirmGooglePlayPurchaseRequestDto Request(long userId = UserId) => new() { UserId = userId, ProductId = ProductId, PurchaseToken = Token };

        private GooglePlayPurchaseService CreateService() => new(
            new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
            new(() => new KeyLocalizer()),
            new(() => NullLogger<GooglePlayPurchaseService>.Instance),
            new(() => new GenericFactory<IAppStoreBillingProvider, PaymentGateway>([store])),
            new(() => quota));

        private async Task SeedPlanAsync()
        {
            _ = context.Set<SubscriptionPlan>().Add(new() { Id = PlanId, Title = "PRO", IsActive = true });
            _ = context.Set<SubscriptionPlanPrice>().Add(new() { Id = 1, SubscriptionPlanId = PlanId, Currency = Currency.USD, Price = 9.99m, BillingInterval = BillingInterval.Monthly });
            _ = context.Set<SubscriptionPlanGatewayMapping>().Add(new() { Id = 1, SubscriptionPlanPriceId = 1, Gateway = PaymentGateway.GooglePlay, ExternalProductId = ProductId, ExternalPlanId = BasePlanId });
            _ = await context.SaveChangesAsync();
        }

        private sealed class FakeStore : IAppStoreBillingProvider
        {
            public StoreSubscriptionPurchaseDto Purchase { get; } = new()
            {
                State = StoreSubscriptionState.Active,
                ProductId = ProductId,
                BasePlanId = BasePlanId,
                ExpiryTime = DateTimeOffset.UtcNow.AddDays(30),
                LatestOrderId = OrderId,
            };

            public int Acknowledgements { get; private set; }

            public bool AcknowledgeFails { get; set; }

            public PaymentGateway ProviderType => PaymentGateway.GooglePlay;

            public Task<ResultData<StoreSubscriptionPurchaseDto>> GetSubscriptionPurchaseAsync([NotNull] string purchaseToken) =>
                Task.FromResult(purchaseToken == Token
                    ? new ResultData<StoreSubscriptionPurchaseDto>(OperationResult.Succeeded) { Data = Purchase }
                    : new ResultData<StoreSubscriptionPurchaseDto>(OperationResult.NotValid) { Errors = [new() { Message = "GooglePlayPurchaseNotFound" }] });

            public Task<ResultData<bool>> AcknowledgeSubscriptionAsync([NotNull] string productId, [NotNull] string purchaseToken)
            {
                if (AcknowledgeFails)
                {
                    return Task.FromResult(new ResultData<bool>(OperationResult.Failed));
                }

                Acknowledgements++;
                Purchase.Acknowledged = true;
                return Task.FromResult(new ResultData<bool>(OperationResult.Succeeded) { Data = true });
            }
        }

        private sealed class KeyLocalizer : IStringLocalizer<GooglePlayPurchaseService>
        {
            public LocalizedString this[string name] => new(name, name);

            public LocalizedString this[string name, params object[] arguments] => new(name, name);

            public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
        }

        /// <summary>Counts activations; any other quota call fails the test.</summary>
        public class QuotaProxy : DispatchProxy
        {
            public Action<ActivateUserSubscriptionRequestDto>? Activate { get; set; }

            public int Activations { get; private set; }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(args);
                if (targetMethod?.Name != nameof(ISubscriptionQuotaService.ActivateSubscriptionAsync))
                {
                    throw new InvalidOperationException($"{targetMethod?.Name} must not be called.");
                }

                Activations++;
                Activate?.Invoke((ActivateUserSubscriptionRequestDto)args[0]!);
                return Task.FromResult(new ResultData<bool>(OperationResult.Succeeded) { Data = true });
            }
        }
    }
}
