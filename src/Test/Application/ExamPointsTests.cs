namespace GamaEdtech.Test.Application
{
    using System.Reflection;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Transaction;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using TestApplicationDBContext = ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>A finished exam's points are given once per attempt, recorded on the attempt itself (until 2026-12-09 a separate
    /// <c>ExamSubmission</c> row said it).</summary>
    public sealed class ExamPointsTests : IDisposable
    {
        private const long AttemptId = 9001;
        private const long UserId = 71;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly TransactionsProxy transactions;
        private readonly ITransactionService transactionService = DispatchProxy.Create<ITransactionService, TransactionsProxy>();

        public ExamPointsTests()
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
            transactions = (TransactionsProxy)transactionService;
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
            GC.SuppressFinalize(this);
        }

        [Fact]
        public async Task AnAttemptsPointsAreGivenOnceWithTheCountdownsTime()
        {
            _ = context.Set<ExamAttempt>().Add(new() { Id = AttemptId, UserId = UserId, ExamId = 1, Status = 1, CreationDate = DateTimeOffset.UtcNow, SyncDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();
            var service = Service();
            Data.Dto.Game.ExamResultDetailResponseDto result = new() { Stats = new() { Total = 10, Valid = 6, Invalid = 3 } };

            var first = await service.RecordExamSubmissionAsync(UserId, AttemptId, result, 600);
            var again = await service.RecordExamSubmissionAsync(UserId, AttemptId, result, 600);

            Assert.Equal((OperationResult.Succeeded, AttemptId), (first.OperationResult, first.Data!.Id));
            Assert.Equal(OperationResult.Duplicate, again.OperationResult);
            var paid = Assert.Single(transactions.Calls);
            Assert.Equal(AttemptId, paid.IdentifierId);
            context.ChangeTracker.Clear();
            var attempt = context.Set<ExamAttempt>().Single(t => t.Id == AttemptId);
            _ = Assert.NotNull(attempt.PointsDate);
            Assert.Equal(600, attempt.TimeSpentSeconds);

            // Someone else's attempt, or one that doesn't exist, gives nothing.
            Assert.Equal(OperationResult.NotFound, (await service.RecordExamSubmissionAsync(UserId + 1, AttemptId, result, 600)).OperationResult);
            _ = Assert.Single(transactions.Calls);
        }

        private GameService Service() => new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
            new(() => new KeyLocalizer()), new(() => NullLogger<GameService>.Instance), new(() => transactionService), Unused<ICacheProvider>(),
            Unused<IExamSource>(), new(DispatchProxy.Create<IApplicationSettingsService, SettingsProxy>), Unused<ISubscriptionQuotaService>(), Unused<IJobScheduler>());

        private static Lazy<T> Unused<T>() => new(() => throw new InvalidOperationException($"{typeof(T).Name} must not be used."));

        /// <summary>Gives each text its key.</summary>
        private sealed class KeyLocalizer : IStringLocalizer<GameService>
        {
            public LocalizedString this[string name] => new(name, name);

            public LocalizedString this[string name, params object[] arguments] => new(name, name);

            public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
        }

        /// <summary>Records the points given; every call succeeds.</summary>
        public class TransactionsProxy : DispatchProxy
        {
            public System.Collections.ObjectModel.Collection<CreateTransactionRequestDto> Calls { get; } = [];

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(args);
                Calls.Add((CreateTransactionRequestDto)args[0]!);
                return Task.FromResult(new ResultData<long>(OperationResult.Succeeded) { Data = Calls.Count });
            }
        }

        /// <summary>Every point setting is 10.</summary>
        public class SettingsProxy : DispatchProxy
        {
            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
                Task.FromResult(new ResultData<long>(OperationResult.Succeeded) { Data = 10 });
        }
    }
}
