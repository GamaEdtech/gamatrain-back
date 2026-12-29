namespace GamaEdtech.Test.Application
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Checkout;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;
    using GamaEdtech.Infrastructure.Provider.PaymentGateway;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Stripe;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // The purchase funnel: what a browser may say about a checkout, how people are counted, and how Stripe's answer is read.
    public sealed class CheckoutInsightTests : IDisposable
    {
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly FakeGateway gateway = new();
        private readonly CheckoutInsightService service;

        public CheckoutInsightTests()
        {
            Environment.SetEnvironmentVariable("Test", "True");
            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["EnableAudit"] = bool.FalseString }).Build());
            _ = services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            _ = services.AddSingleton<TestApplicationDBContext>();
            _ = services.AddSingleton<IEntityContext>(provider => provider.GetRequiredService<TestApplicationDBContext>());
            _ = services.AddTransient(typeof(IRepository<,>), typeof(GenericEntityRepository<,>));
            _ = services.AddSingleton<IUnitOfWorkProvider, UnitOfWorkProvider>();
            serviceProvider = services.BuildServiceProvider();
            context = serviceProvider.GetRequiredService<TestApplicationDBContext>();
            service = new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => throw new InvalidOperationException("no text is needed")), new(() => NullLogger<CheckoutInsightService>.Instance), new(() => gateway));
        }

        [Theory]
        [InlineData("in", "IN")]
        [InlineData("XX", null)]
        [InlineData("T1", null)]
        [InlineData("", null)]
        [InlineData("India", null)]
        public void OnlyARealCountryCodeIsKept(string value, string? expected) => Assert.Equal(expected, CheckoutSourceRules.Country(value));

        [Theory]
        [InlineData("/paper/43281/Some-title?token=secret&email=a@b.c", "/paper/43281/Some-title", "Paper", 43281L)]
        [InlineData("/exam/2036", "/exam/2036", "Exam", 2036L)]
        [InlineData("/tutorial/1862/Home-Safety#quiz", "/tutorial/1862/Home-Safety", "Tutorial", 1862L)]
        [InlineData("/user/subscription", "/user/subscription", null, null)]
        [InlineData("/paper/12abc", "/paper/12abc", null, null)]
        [InlineData("https://evil.example/paper/1", null, null, null)]
        public void ThePathLosesItsQueryAndNamesItsContent(string value, string? path, string? type, long? id)
        {
            Assert.Equal(path, CheckoutSourceRules.Path(value));
            Assert.Equal((type, id), CheckoutSourceRules.Content(path));
        }

        [Theory]
        [InlineData("https://www.google.com/", null, null, "Search")]
        [InlineData("https://www.google.co.in/search?q=x", null, null, "Search")]
        [InlineData("https://gemini.google.com/", null, null, "AiAssistant")]
        [InlineData("https://chatgpt.com/", null, null, "AiAssistant")]
        [InlineData(null, "chatgpt.com", null, "AiAssistant")]
        [InlineData("android-app://org.telegram.messenger/", null, null, "Social")]
        [InlineData("https://notgoogle.example/", null, null, "Referral")]
        [InlineData("https://gamatrain.com/paper/1", null, null, "Direct")]
        [InlineData("android-app://com.gamatrain.app/", null, null, "Direct")]
        [InlineData(null, null, null, "Direct")]
        [InlineData("https://www.google.com/", "newsletter", "email", "Email")]
        [InlineData("https://www.google.com/", "google", "cpc", "Campaign")]
        public void AVisitGetsItsChannel(string? referrer, string? source, string? medium, string expected) =>
            Assert.Equal(expected, CheckoutSourceRules.Channel(CheckoutSourceRules.Referrer(referrer), source, medium));

        [Fact]
        public void PeopleAreCountedOnceAndSomeoneWhoPaidInTheEndIsNotRefused()
        {
            var date = DateTimeOffset.UtcNow;
            List<CheckoutRowDto> rows =
            [
                // Refused twice, then paid.
                new() { UserId = 1, CreationDate = date, Failed = true, TriedCard = true, DeclineCode = "insufficient_funds", Country = "IN" },
                new() { UserId = 1, CreationDate = date, Failed = true, TriedCard = true, DeclineCode = "insufficient_funds", Country = "IN" },
                new() { UserId = 1, CreationDate = date, Paid = true, Usd = 5, Country = "IN" },
                // Refused twice for one reason, never paid.
                new() { UserId = 2, CreationDate = date, Failed = true, TriedCard = true, DeclineCode = "do_not_honor", Country = "EG" },
                new() { UserId = 2, CreationDate = date, Failed = true, TriedCard = true, DeclineCode = "do_not_honor", Country = "EG" },
                // Left without trying a card.
                new() { UserId = 3, CreationDate = date, Failed = true, Country = "EG" },
            ];

            var counts = PurchaseFunnelRules.Count(rows);
            Assert.Equal((6, 3, 2, 1, 1, 5m), (counts.Checkouts, counts.People, counts.TriedCard, counts.Paid, counts.CouldNotPay, counts.RevenueUsd));

            var decline = Assert.Single(PurchaseFunnelRules.Declines(rows));
            Assert.Equal(("do_not_honor", 1), (decline.Code, decline.People));

            var egypt = PurchaseFunnelRules.Group(rows, t => t.Country)[0];
            Assert.Equal(("EG", 2, "do_not_honor"), (egypt.Key, egypt.Counts.People, egypt.TopDeclineCode));
        }

        // The shape Stripe answered in test mode for an expired checkout: the PaymentIntent is cancelled with no error left on it.
        [Fact]
        public void TheReasonIsReadFromTheChargeOfACancelledPayment()
        {
            var outcome = StripePaymentGatewayProvider.ToCheckoutOutcome(
            [
                new PaymentIntent
                {
                    Status = "canceled",
                    LatestCharge = new Charge
                    {
                        Paid = false,
                        FailureCode = "card_declined",
                        Outcome = new() { Reason = "insufficient_funds" },
                        PaymentMethodDetails = new() { Card = new() { Country = "US" } },
                    },
                },
            ]);

            Assert.Equal((true, "insufficient_funds", "US"), (outcome.TriedCard, outcome.DeclineCode, outcome.CardCountry));
        }

        [Fact]
        public void AnUnfinishedBankConfirmationAndAnUntouchedCheckoutAreToldApart()
        {
            var unfinished = StripePaymentGatewayProvider.ToCheckoutOutcome([new PaymentIntent { Status = "canceled" }]);
            Assert.Equal((true, "authentication_incomplete"), (unfinished.TriedCard, unfinished.DeclineCode));

            var untouched = StripePaymentGatewayProvider.ToCheckoutOutcome([]);
            Assert.Equal((false, null), (untouched.TriedCard, untouched.DeclineCode));
        }

        [Fact]
        public async Task ACheckoutIsRecordedEnrichedAndReported()
        {
            var paid = AddPayment(userId: 1, PaymentStatus.Paid, "in_paid");
            var refused = AddPayment(userId: 2, PaymentStatus.Failed, "cs_refused");
            // Before the funnel existed: no insight row yet, the job makes one.
            var old = AddPayment(userId: 3, PaymentStatus.Failed, "cs_old");
            // Never reached Stripe's page.
            _ = AddPayment(userId: 4, PaymentStatus.Failed, transactionId: null);
            _ = await context.SaveChangesAsync();

            await service.RecordCheckoutAsync(paid.Id, new() { Country = "GH", Device = "mobile", Platform = "Pwa", Path = "/paper/9/x?y=z", Referrer = "https://chatgpt.com/" });
            await service.RecordCheckoutAsync(refused.Id, new() { Country = "IN", Device = "toaster", Platform = "Website", Path = "/user/subscription" });
            gateway.Outcomes["in_paid"] = new() { TriedCard = true, CardCountry = "GH" };
            gateway.Outcomes["cs_refused"] = new() { TriedCard = true, DeclineCode = "insufficient_funds", CardCountry = "IN" };
            gateway.Outcomes["cs_old"] = new() { TriedCard = true, DeclineCode = "do_not_honor", CardCountry = "EG" };

            Assert.Equal(3, (await service.EnrichCheckoutsAsync()).Data);
            Assert.Equal(0, (await service.EnrichCheckoutsAsync()).Data);

            var report = (await service.GetPurchaseFunnelAsync(new())).Data!;
            Assert.Equal((3, 3, 1, 2, 5m), (report.Totals.People, report.Totals.TriedCard, report.Totals.Paid, report.Totals.CouldNotPay, report.Totals.RevenueUsd));
            Assert.Equal(0, report.NotChecked);
            Assert.Equal(5m, report.Countries.Single(t => t.Key == "GH").TotalRevenueUsd);
            Assert.Equal("EG", report.Countries.Single(t => t.TopDeclineCode == "do_not_honor").Key);
            Assert.Equal(1, report.Platforms.Single(t => t.Key == "Pwa").Counts.Paid);
            Assert.Equal(1, report.Channels.Single(t => t.Key == "AiAssistant").Counts.Paid);
            Assert.Equal(("Paper", 9L), (report.Content[0].ContentType, report.Content[0].ContentId));
            Assert.Null((await context.Set<CheckoutInsight>().SingleAsync(t => t.PaymentId == refused.Id)).Device);
            _ = Assert.NotNull((await context.Set<CheckoutInsight>().SingleAsync(t => t.PaymentId == old.Id)).CheckedDate);

            var mobile = (await service.GetPurchaseFunnelAsync(new() { Device = "Mobile" })).Data!;
            Assert.Equal((1, 1), (mobile.Totals.People, mobile.Totals.Paid));
        }

        [Fact]
        public async Task AnUnreachableGatewayLeavesTheCheckoutForTheNextRun()
        {
            var payment = AddPayment(userId: 1, PaymentStatus.Failed, "cs_1");
            _ = await context.SaveChangesAsync();
            gateway.Down = true;
            Assert.Equal(0, (await service.EnrichCheckoutsAsync()).Data);

            gateway.Down = false;
            gateway.Outcomes["cs_1"] = new();
            Assert.Equal(1, (await service.EnrichCheckoutsAsync()).Data);
            Assert.False((await context.Set<CheckoutInsight>().SingleAsync(t => t.PaymentId == payment.Id)).TriedCard);
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        private Payment AddPayment(long userId, PaymentStatus status, string? transactionId)
        {
            Payment payment = new()
            {
                UserId = userId,
                Amount = 5,
                Currency = Currency.USD,
                Status = status,
                Gateway = PaymentGateway.Stripe,
                Kind = PaymentKind.NewSubscription,
                CreationDate = DateTimeOffset.UtcNow.AddMinutes(-5),
                VerifyDate = DateTimeOffset.UtcNow.AddMinutes(-4),
                TransactionId = transactionId,
                UserSubscription = new() { UserId = userId, SubscriptionPlanId = 1, Status = UserSubscriptionStatus.Active, CreationDate = DateTimeOffset.UtcNow, PricePaid = 5, Currency = Currency.USD, BillingInterval = BillingInterval.Monthly },
            };
            _ = context.Add(payment);
            return payment;
        }

        private sealed class FakeGateway : IGenericFactory<IRecurringPaymentGatewayProvider, PaymentGateway>, IRecurringPaymentGatewayProvider
        {
            public Dictionary<string, CheckoutOutcomeDto> Outcomes { get; } = [];

            public bool Down { get; set; }

            public PaymentGateway ProviderType => PaymentGateway.Stripe;

            public IRecurringPaymentGatewayProvider? GetProvider(PaymentGateway providerType, bool returnFirstItemIfNotMatch = false) => this;

            public Task<ResultData<CheckoutOutcomeDto>> GetCheckoutOutcomeAsync([NotNull] string transactionId)
            {
                var answer = Outcomes.TryGetValue(transactionId, out var outcome)
                    ? new ResultData<CheckoutOutcomeDto>(OperationResult.Succeeded) { Data = outcome }
                    : new(OperationResult.NotFound);
                return Task.FromResult(Down ? new(OperationResult.Failed) : answer);
            }

            public Task<ResultData<CreateResponseDto>> CreateSubscriptionCheckoutAsync([NotNull] CreateSubscriptionCheckoutRequestDto requestDto) => throw new NotSupportedException();

            public Task<ResultData<RecurringWebhookEventDto>> ParseWebhookEventAsync([NotNull] HttpRequest request) => throw new NotSupportedException();

            public Task<ResultData<bool>> CancelSubscriptionAsync([NotNull] string externalSubscriptionId) => throw new NotSupportedException();

            public Task<ResultData<bool>> ResumeSubscriptionAsync([NotNull] string externalSubscriptionId) => throw new NotSupportedException();

            public Task<ResultData<bool>> TerminateSubscriptionAsync([NotNull] string externalSubscriptionId) => throw new NotSupportedException();

            public Task<ResultData<RefundPaymentResultDto>> RefundPaymentAsync(long paymentId, [NotNull] string externalTransactionId) => throw new NotSupportedException();

            public Task<ResultData<SwitchSubscriptionPlanResultDto>> SwitchSubscriptionPlanAsync([NotNull] string externalSubscriptionId, [NotNull] string newExternalPriceId, bool immediate, long targetSubscriptionPlanId, decimal targetPricePaid, [NotNull] BillingInterval targetBillingInterval) => throw new NotSupportedException();

            public Task<ResultData<decimal>> PreviewSwitchSubscriptionPlanAsync([NotNull] string externalSubscriptionId, [NotNull] string newExternalPriceId) => throw new NotSupportedException();

            public Task<ResultData<SubscriptionStatusResponseDto>> GetSubscriptionStatusAsync([NotNull] string externalSubscriptionId) => throw new NotSupportedException();
        }
    }
}
