namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    public class GameServiceTests
    {
        [Fact]
        public async Task SpendingOnMultimediaIsRefusedBeforeAnyChargeSinceMultimediaWasRemoved()
        {
            // Every dependency throws if touched: the refusal must come before any quota or wallet work.
            var service = new GameService(Unused<IUnitOfWorkProvider>(), Unused<IHttpContextAccessor>(), Unused<IStringLocalizer<GameService>>(),
                Unused<ILogger<GameService>>(), Unused<ITransactionService>(), Unused<ICacheProvider>(), Unused<IExamSource>(),
                Unused<IApplicationSettingsService>(), Unused<ISubscriptionQuotaService>(), Unused<IJobScheduler>());

            var result = await service.SpendPointsAsync(new() { UserId = 1, Points = 5, IdentifierId = 9, ContentType = ContentType.Multimedia });

            Assert.Equal(OperationResult.NotValid, result.OperationResult);
        }

        [Fact]
        public async Task SpendingWithoutAContentTypeIsRefusedBeforeAnyQuotaIsUsed()
        {
            // The old points -> $GET withdraw sent no content type; it used to spend a subscriber's test-download quota and
            // leave their points untouched, so tokens could be sent again and again.
            var service = new GameService(Unused<IUnitOfWorkProvider>(), Unused<IHttpContextAccessor>(), Unused<IStringLocalizer<GameService>>(),
                Unused<ILogger<GameService>>(), Unused<ITransactionService>(), Unused<ICacheProvider>(), Unused<IExamSource>(),
                Unused<IApplicationSettingsService>(), Unused<ISubscriptionQuotaService>(), Unused<IJobScheduler>());

            var result = await service.SpendPointsAsync(new() { UserId = 1, Points = 100_000, IdentifierId = 0, ContentType = null! });

            Assert.Equal(OperationResult.NotValid, result.OperationResult);
        }

        private static Lazy<T> Unused<T>() => new(() => throw new InvalidOperationException($"{typeof(T).Name} must not be used."));
    }
}
