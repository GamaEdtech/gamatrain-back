namespace GamaEdtech.Test.Application
{
    using System.Collections.ObjectModel;
    using System.Reflection;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Data.Dto.TwoFactor;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;
    using GamaEdtech.Presentation.ViewModel.Subscription;

    using Microsoft.AspNetCore.Authorization;
    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.Mvc;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using AdminSubscriptionsController = GamaEdtech.Presentation.Api.Areas.Admin.Controllers.SubscriptionsController;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Admin refund of one subscription payment (POST admin/subscriptions/users/{id}/payments/{paymentId}/refund): step-up
    /// code first, only the chosen payment, once, and the subscription ends only when asked.
    /// </summary>
    public sealed class SubscriptionPaymentRefundTests : IDisposable
    {
        private const long AdminId = 5;
        private const long UserId = 10;

        private readonly ExamAnalysisServiceTests.TestApplicationDBContext context;
        private readonly ServiceProvider serviceProvider;

        public SubscriptionPaymentRefundTests()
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
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
            GC.SuppressFinalize(this);
        }

        [Fact]
        public async Task WrongTwoFactorCodeRefundsNothing()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 1);
            var service = CreateService(accept: false, out var gateway, out _);

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: true));

            Assert.Equal("InvalidTwoFactorCode", Assert.Single(result.Errors!).Message);
            Assert.Empty(gateway.Calls);
            Assert.Equal(PaymentStatus.Paid, (await PaymentAsync(paymentIds[0])).Status);
        }

        [Fact]
        public async Task OnlyTheChosenPaymentIsRefundedAndTheSubscriptionStays()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 3);
            var service = CreateService(accept: true, out var gateway, out var quota);

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[2], cancel: false));

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.False(result.Data!.SubscriptionCancelled);
            Assert.Equal([$"refund {paymentIds[2]} in_2"], gateway.Calls);
            Assert.Empty(quota.Cancelled);

            var refunded = await PaymentAsync(paymentIds[2]);
            Assert.Equal(PaymentStatus.Refunded, refunded.Status);
            Assert.Equal(19m, refunded.RefundedAmount);
            Assert.Equal("re_1", refunded.RefundTransactionId);
            Assert.Equal(AdminId, refunded.RefundedByUserId);
            _ = Assert.NotNull(refunded.RefundDate);
            Assert.Equal(PaymentStatus.Paid, (await PaymentAsync(paymentIds[0])).Status);
            Assert.Equal(PaymentStatus.Paid, (await PaymentAsync(paymentIds[1])).Status);

            var email = result.Data.EmailNotification!;
            Assert.Equal(UserId, email.UserId);
            Assert.Equal("19.00 USD", email.Amount);
            Assert.StartsWith("Your subscription is still active and renews on ", email.SubscriptionNote, StringComparison.Ordinal);
        }

        [Fact]
        public async Task CancellingEndsTheSubscriptionAfterTheRefund()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 1);
            var service = CreateService(accept: true, out var gateway, out var quota);

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: true));

            Assert.True(result.Data!.SubscriptionCancelled);
            Assert.Equal([$"refund {paymentIds[0]} in_0", "terminate sub_1"], gateway.Calls);
            Assert.Equal([subscriptionId], quota.Cancelled);
            Assert.Equal("Your subscription has ended, and you won't be charged for it again.", result.Data.EmailNotification!.SubscriptionNote);
        }

        [Fact]
        public async Task CancellationAlreadyRequestedByTheCustomerIsSaidInTheEmail()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 1, cancelAtPeriodEnd: true);
            var service = CreateService(accept: true, out _, out _);

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: false));

            Assert.EndsWith("and won't renew.", result.Data!.EmailNotification!.SubscriptionNote, StringComparison.Ordinal);
        }

        [Fact]
        public async Task RefusedRefundChangesNothing()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 1);
            var service = CreateService(accept: true, out var gateway, out var quota);
            gateway.FailRefund = true;

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: true));

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Null(result.Data);
            Assert.Equal(PaymentStatus.Paid, (await PaymentAsync(paymentIds[0])).Status);
            Assert.DoesNotContain("terminate sub_1", gateway.Calls);
            Assert.Empty(quota.Cancelled);
        }

        [Fact]
        public async Task FailedCancellationStillReportsTheRefund()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 1);
            var service = CreateService(accept: true, out var gateway, out _);
            gateway.FailTerminate = true;

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: true));

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.False(result.Data!.SubscriptionCancelled);
            Assert.Equal(PaymentStatus.Refunded, (await PaymentAsync(paymentIds[0])).Status);
            Assert.Equal("Your subscription is still active for now.", result.Data.EmailNotification!.SubscriptionNote);
        }

        [Fact]
        public async Task PaymentIsRefundedOnce()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 1);
            var service = CreateService(accept: true, out var gateway, out _);
            _ = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: false));

            var again = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: false));

            Assert.Equal("PaymentAlreadyRefunded", Assert.Single(again.Errors!).Message);
            _ = Assert.Single(gateway.Calls);
        }

        [Fact]
        public async Task PaymentOfAnEarlierPeriodIsNotRefunded()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 2);
            var service = CreateService(accept: true, out var gateway, out _);

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: false));

            Assert.Equal("PaymentPeriodEnded", Assert.Single(result.Errors!).Message);
            Assert.Empty(gateway.Calls);
        }

        [Fact]
        public async Task RenewalEndsTheEarlierPeriodEvenWhenItsMonthIsNotOverByDate()
        {
            // The renewal's payment is recorded a little before the earlier payment is a full month old.
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 1);
            _ = context.Set<Payment>().Add(NewPayment(subscriptionId, "in_next", amount: 19, daysAgo: 0));
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var service = CreateService(accept: true, out var gateway, out _);

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: false));

            Assert.Equal("PaymentPeriodEnded", Assert.Single(result.Errors!).Message);
            Assert.Empty(gateway.Calls);
        }

        [Fact]
        public async Task AnotherSubscriptionsPaymentIsNotFound()
        {
            var (subscriptionId, _) = await AddSubscriptionAsync(payments: 1);
            var (_, others) = await AddSubscriptionAsync(payments: 1, prefix: "other");
            var service = CreateService(accept: true, out var gateway, out _);

            var result = await service.RefundSubscriptionPaymentAsync(Request(subscriptionId, others[0], cancel: false));

            Assert.Equal(OperationResult.NotFound, result.OperationResult);
            Assert.Empty(gateway.Calls);
        }

        [Fact]
        public async Task OnlyTheCurrentPeriodsPaymentsAreListedWithoutFreeOnes()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 3);
            var upgrade = NewPayment(subscriptionId, "in_upgrade", amount: 5, daysAgo: 0);
            upgrade.Kind = PaymentKind.PlanSwitch;
            await context.Set<Payment>().AddRangeAsync(upgrade, NewPayment(subscriptionId, "in_free", amount: 0, daysAgo: 0));
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var service = CreateService(accept: true, out _, out _);

            var result = await service.GetSubscriptionPaymentsAsync(subscriptionId);

            Assert.Equal([upgrade.Id, paymentIds[2]], result.Data!.Select(t => t.Id));
            Assert.All(result.Data!, t => Assert.True(t.Refundable));
        }

        [Fact]
        public void EndpointIsAdminOnlyAndTakesTheCallersCode()
        {
            var controller = typeof(AdminSubscriptionsController);
            Assert.Equal([nameof(Role.Admin)], controller.GetCustomAttribute<PermissionAttribute>()!.Roles!);

            var action = controller.GetMethod(nameof(AdminSubscriptionsController.RefundSubscriptionPayment))!;
            Assert.Equal("users/{id:long}/payments/{paymentId:long}/refund", action.GetCustomAttribute<HttpPostAttribute>()!.Template);
            Assert.Null(action.GetCustomAttribute<AllowAnonymousAttribute>());
            Assert.NotNull(typeof(RefundSubscriptionPaymentRequestViewModel).GetProperty(nameof(RefundSubscriptionPaymentRequestViewModel.TwoFactorCode))!
                .GetCustomAttribute<Common.DataAnnotation.RequiredAttribute>());
        }

        private static RefundSubscriptionPaymentRequestDto Request(long subscriptionId, long paymentId, bool cancel) => new()
        {
            UserSubscriptionId = subscriptionId,
            PaymentId = paymentId,
            AdminUserId = AdminId,
            TwoFactorCode = "123456",
            CancelSubscription = cancel,
        };

        private SubscriptionService CreateService(bool accept, out GatewayProxy gateway, out QuotaServiceProxy quota)
        {
            var provider = DispatchProxy.Create<IRecurringPaymentGatewayProvider, GatewayProxy>();
            gateway = (GatewayProxy)provider;
            var quotaService = DispatchProxy.Create<ISubscriptionQuotaService, QuotaServiceProxy>();
            quota = (QuotaServiceProxy)quotaService;
            var factory = DispatchProxy.Create<IGenericFactory<IRecurringPaymentGatewayProvider, PaymentGateway>, FactoryProxy>();
            ((FactoryProxy)(object)factory).Provider = provider;

            return new(
                new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
                new(() => throw new InvalidOperationException("http context touched")),
                new(() => new KeyLocalizer()),
                new(() => NullLogger<SubscriptionService>.Instance),
                new(() => throw new InvalidOperationException("payment service touched")),
                new(() => throw new InvalidOperationException("configuration touched")),
                new(() => quotaService),
                new(() => factory),
                new(() => throw new InvalidOperationException("identity touched")),
                new(() => throw new InvalidOperationException("email touched")),
                new(() => throw new InvalidOperationException("settings touched")),
                new(() => throw new InvalidOperationException("data protection touched")),
                new(() => new FakeTwoFactorService(accept)),
                new(() => throw new InvalidOperationException("campaigns touched")));
        }

        private Task<Payment> PaymentAsync(long id) => context.Set<Payment>().AsNoTracking().SingleAsync(t => t.Id == id);

        [Fact]
        public async Task DashboardOverviewCountsARefundOutsideRevenue()
        {
            var (subscriptionId, paymentIds) = await AddSubscriptionAsync(payments: 1);
            _ = context.Set<Payment>().Add(NewPayment(subscriptionId, "in_kept", 30, daysAgo: 3));
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var refund = await CreateService(accept: true, out _, out _).RefundSubscriptionPaymentAsync(Request(subscriptionId, paymentIds[0], cancel: false));
            Assert.Equal(OperationResult.Succeeded, refund.OperationResult);
            Assert.Equal(PaymentStatus.Refunded, (await PaymentAsync(paymentIds[0])).Status);
            var dashboard = new AdminDashboardService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(() => new HttpContextAccessor())
                , new(() => null!), new(() => NullLogger<AdminDashboardService>.Instance), new(() => null!));

            var overview = (await dashboard.GetOverviewAsync(null, null)).Data!;

            Assert.Equal(30m, overview.RevenueUsd);
            Assert.Equal(1, Assert.Single(overview.Revenue).Count);
            Assert.Equal(19m, overview.RefundedUsd);
            Assert.Equal(1, overview.RefundedPayments);
            var day = Assert.Single(overview.Daily, t => t.RefundedPayments > 0);
            Assert.Equal((0m, 0, 19m), (day.RevenueUsd, day.PaidPayments, day.RefundedUsd));
        }

        private async Task<(long SubscriptionId, List<long> PaymentIds)> AddSubscriptionAsync(int payments, bool cancelAtPeriodEnd = false, string prefix = "in")
        {
            if (!await context.Set<SubscriptionPlan>().AnyAsync())
            {
                _ = context.Set<SubscriptionPlan>().Add(new() { Id = 1, Title = "Plus", IsActive = true });
            }

            var subscription = new UserSubscription
            {
                UserId = UserId,
                SubscriptionPlanId = 1,
                Status = UserSubscriptionStatus.Active,
                CreationDate = DateTimeOffset.UtcNow.AddMonths(-payments),
                ExpirationDate = DateTimeOffset.UtcNow.AddDays(10),
                PricePaid = 19,
                Currency = Currency.USD,
                BillingInterval = BillingInterval.Monthly,
                ExternalSubscriptionId = "sub_1",
                CancelAtPeriodEnd = cancelAtPeriodEnd,
            };
            _ = context.Set<UserSubscription>().Add(subscription);
            _ = await context.SaveChangesAsync();

            var rows = Enumerable.Range(0, payments).Select(i => NewPayment(subscription.Id, $"{prefix}_{i}", 19, daysAgo: 1 + (31 * (payments - 1 - i)))).ToList();
            context.Set<Payment>().AddRange(rows);
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            return (subscription.Id, rows.ConvertAll(t => t.Id));
        }

        private static Payment NewPayment(long subscriptionId, string transactionId, decimal amount, int daysAgo) => new()
        {
            UserId = UserId,
            UserSubscriptionId = subscriptionId,
            Amount = amount,
            Currency = Currency.USD,
            Status = PaymentStatus.Paid,
            Gateway = PaymentGateway.Stripe,
            Kind = PaymentKind.Renewal,
            TransactionId = transactionId,
            CreationDate = DateTimeOffset.UtcNow.AddDays(-daysAgo),
        };

        private sealed class KeyLocalizer : IStringLocalizer<SubscriptionService>
        {
            public LocalizedString this[string name] => new(name, name);
            public LocalizedString this[string name, params object[] arguments] => new(name, name);
            public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
        }

        private sealed class FakeTwoFactorService(bool accept) : ITwoFactorService
        {
            public Task<ResultData<bool>> VerifyCodeAsync(long userId, string? code) => Task.FromResult(accept && userId == AdminId
                ? new ResultData<bool>(OperationResult.Succeeded) { Data = true }
                : new ResultData<bool>(OperationResult.NotValid) { Data = false, Errors = [new() { Message = "InvalidTwoFactorCode" }] });

            public Task<ResultData<TwoFactorStatusDto>> GetStatusAsync(long userId) => throw new NotSupportedException();
            public Task<ResultData<string>> SendSetupEmailCodeAsync(long userId) => throw new NotSupportedException();
            public Task<ResultData<AuthenticatorSetupDto>> BeginSetupAsync(long userId, string? emailCode) => throw new NotSupportedException();
            public Task<ResultData<bool>> EnableAsync(long userId, string? code) => throw new NotSupportedException();
            public Task<ResultData<bool>> DisableAsync(long userId, string? code) => throw new NotSupportedException();
            public Task<ResultData<bool>> ResetForUserAsync(long adminUserId, string? adminCode, long targetUserId) => throw new NotSupportedException();
        }

        public class FactoryProxy : DispatchProxy
        {
            public IRecurringPaymentGatewayProvider? Provider { get; set; }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Provider;
        }

        public class GatewayProxy : DispatchProxy
        {
            public Collection<string> Calls { get; } = [];
            public bool FailRefund { get; set; }
            public bool FailTerminate { get; set; }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(args);
                switch (targetMethod?.Name)
                {
                    case nameof(IRecurringPaymentGatewayProvider.RefundPaymentAsync):
                        Calls.Add($"refund {args[0]} {args[1]}");
                        return Task.FromResult(FailRefund
                            ? new ResultData<RefundPaymentResultDto>(OperationResult.Failed) { Errors = [new() { Message = "refused" }] }
                            : new(OperationResult.Succeeded) { Data = new() { RefundTransactionId = "re_1", Amount = 19 } });
                    case nameof(IRecurringPaymentGatewayProvider.TerminateSubscriptionAsync):
                        Calls.Add($"terminate {args[0]}");
                        return Task.FromResult(new ResultData<bool>(FailTerminate ? OperationResult.Failed : OperationResult.Succeeded) { Data = !FailTerminate });
                    default:
                        throw new NotSupportedException(targetMethod?.Name);
                }
            }
        }

        public class QuotaServiceProxy : DispatchProxy
        {
            public Collection<long> Cancelled { get; } = [];

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                if (targetMethod?.Name != nameof(ISubscriptionQuotaService.CancelSubscriptionAsync))
                {
                    throw new NotSupportedException(targetMethod?.Name);
                }

                ArgumentNullException.ThrowIfNull(args);
                Cancelled.Add((long)args[0]!);
                return Task.FromResult(new ResultData<bool>(OperationResult.Succeeded) { Data = true });
            }
        }
    }
}
