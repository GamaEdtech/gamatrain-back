namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.Extensions.Localization;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>Google Play is paid for in the Android app only: the website's checkout must never start one.</summary>
    public class GooglePlayCheckoutGuardTests
    {
        [Fact]
        public async Task ACheckoutWithGooglePlayIsRefusedBeforeAnythingIsWritten()
        {
            // Every dependency but the localizer throws if touched: the refusal comes first.
            var service = new PaymentService(
                Unused<GamaEdtech.Common.DataAccess.UnitOfWork.IUnitOfWorkProvider>(), Unused<Microsoft.AspNetCore.Http.IHttpContextAccessor>(), new(() => new KeyLocalizer()),
                new(() => Microsoft.Extensions.Logging.Abstractions.NullLogger<PaymentService>.Instance), Unused<GamaEdtech.Common.Service.Factory.IGenericFactory<GamaEdtech.Infrastructure.Interface.IPaymentGatewayProvider, PaymentGateway>>(),
                Unused<Microsoft.Extensions.Configuration.IConfiguration>(), Unused<GamaEdtech.Application.Interface.ITransactionService>(), Unused<GamaEdtech.Application.Interface.IIdentityService>(),
                Unused<GamaEdtech.Common.Service.Factory.IGenericFactory<GamaEdtech.Infrastructure.Interface.ICurrencyConverterProvider, Currency>>(), Unused<GamaEdtech.Application.Interface.ISubscriptionQuotaService>(),
                Unused<GamaEdtech.Common.Service.Factory.IGenericFactory<GamaEdtech.Infrastructure.Interface.IRecurringPaymentGatewayProvider, PaymentGateway>>(),
                Unused<GamaEdtech.Application.Interface.IGooglePlayPurchaseService>());

            var result = await service.CreatePaymentAsync(new() { UserId = 1, Amount = 10, Currency = Currency.USD, Gateway = PaymentGateway.GooglePlay });

            Assert.Equal(OperationResult.NotValid, result.OperationResult);
            Assert.Equal("GooglePlayPurchaseInApp", result.Errors!.Single().Message);
        }

        private static Lazy<T> Unused<T>() => new(() => throw new InvalidOperationException($"{typeof(T).Name} must not be used."));

        private sealed class KeyLocalizer : IStringLocalizer<PaymentService>
        {
            public LocalizedString this[string name] => new(name, name);

            public LocalizedString this[string name, params object[] arguments] => new(name, name);

            public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
        }
    }
}
