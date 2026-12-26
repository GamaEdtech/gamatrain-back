namespace GamaEdtech.Test.Core
{
    using GamaEdtech.Common.Localization;

    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    // Every request reads the active languages: one database read a minute, and never an error when that read fails.
    public sealed class ActiveLanguageCacheTests : IDisposable
    {
        private readonly TestClock clock = new();
        private readonly ActiveLanguageCache cache;

        public ActiveLanguageCacheTests() => cache = new(new(() => NullLogger<ActiveLanguageCache>.Instance)) { Clock = clock };

        [Fact]
        public async Task ManyRequestsAtOnceReadTheDatabaseOnce()
        {
            var loads = 0;
            async Task<IReadOnlyList<string?>> LoadAsync()
            {
                _ = Interlocked.Increment(ref loads);
                await Task.Delay(50);
                return ["fa", "en"];
            }

            var answers = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => cache.GetAsync(LoadAsync))));

            Assert.Equal(1, loads);
            Assert.All(answers, t => Assert.Equal(["fa", "en"], t));
        }

        [Fact]
        public async Task AFailedReadAnswersTheDefaultLanguageAndIsNotRepeatedByEveryRequest()
        {
            var loads = 0;
            Task<IReadOnlyList<string?>> FailAsync()
            {
                loads++;
                throw new InvalidOperationException("Timeout expired.");
            }

            Assert.Equal([DefaultLanguageCode], await cache.GetAsync(FailAsync));
            Assert.Equal([DefaultLanguageCode], await cache.GetAsync(FailAsync));
            Assert.Equal(1, loads);
        }

        [Fact]
        public async Task AFailedRefreshKeepsTheLastKnownLanguagesUntilTheDatabaseAnswersAgain()
        {
            Assert.Equal(["fa", "en"], await cache.GetAsync(() => Task.FromResult<IReadOnlyList<string?>>(["fa", "en"])));

            clock.Now += TimeSpan.FromMinutes(2);
            Assert.Equal(["fa", "en"], await cache.GetAsync(() => throw new InvalidOperationException("Timeout expired.")));

            clock.Now += TimeSpan.FromSeconds(11);
            Assert.Equal(["en"], await cache.GetAsync(() => Task.FromResult<IReadOnlyList<string?>>(["en"])));
        }

        [Fact]
        public async Task ASlowRefreshHoldsUpOnlyTheRequestThatDoesIt()
        {
            _ = await cache.GetAsync(() => Task.FromResult<IReadOnlyList<string?>>(["fa"]));
            clock.Now += TimeSpan.FromMinutes(2);

            using SemaphoreSlim database = new(0);
            var refresh = cache.GetAsync(async () =>
            {
                await database.WaitAsync();
                return ["en"];
            });

            Assert.Equal(["fa"], await cache.GetAsync(() => throw new InvalidOperationException("Only one request refreshes.")));
            Assert.False(refresh.IsCompleted);

            _ = database.Release();
            Assert.Equal(["en"], await refresh);
        }

        public void Dispose() => cache.Dispose();

        private sealed class TestClock : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 10, 30, 0, TimeSpan.Zero);

            public override DateTimeOffset GetUtcNow() => Now;
        }
    }
}
