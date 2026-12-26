namespace GamaEdtech.Common.Localization
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.Threading;
    using System.Threading.Tasks;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.DataAnnotation;

    using Microsoft.Extensions.Logging;

    /// <summary>
    /// One request refreshes the codes at a time; the others keep using the ones in memory meanwhile, so a slow database
    /// never holds up every request here. An admin's language change shows within <see cref="Lifetime"/>.
    /// </summary>
    [ServiceLifetime(Microsoft.Extensions.DependencyInjection.ServiceLifetime.Singleton)]
    public sealed class ActiveLanguageCache(Lazy<ILogger<ActiveLanguageCache>> logger) : IActiveLanguageCache, IDisposable
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(10);

        private readonly SemaphoreSlim refreshing = new(1, 1);
        private volatile Entry? current;

        /// <summary>For tests; the system's clock otherwise.</summary>
        public TimeProvider Clock { get; init; } = TimeProvider.System;

        public async Task<IReadOnlyList<string?>> GetAsync([NotNull] Func<Task<IReadOnlyList<string?>>> load)
        {
            var known = current;
            if (IsFresh(known))
            {
                return known.Codes;
            }

            // Only the first requests after a start wait for the one that loads: there is nothing to answer them with yet.
            if (!await refreshing.WaitAsync(known is null ? Timeout.InfiniteTimeSpan : TimeSpan.Zero))
            {
                return known!.Codes;
            }

            try
            {
                known = current;
                if (!IsFresh(known))
                {
                    known = await LoadAsync(load, known);
                    current = known;
                }

                return known.Codes;
            }
            finally
            {
                _ = refreshing.Release();
            }
        }

        public void Dispose() => refreshing.Dispose();

        private async Task<Entry> LoadAsync(Func<Task<IReadOnlyList<string?>>> load, Entry? known)
        {
            try
            {
                return new(await load(), Clock.GetUtcNow() + Lifetime);
            }
            catch (Exception exc)
            {
                logger.Value.LogError(exc, "The active languages could not be read; using the last known ones");
                return new(known?.Codes ?? [Constants.DefaultLanguageCode], Clock.GetUtcNow() + RetryAfterFailure);
            }
        }

        private bool IsFresh([NotNullWhen(true)] Entry? entry) => entry is not null && Clock.GetUtcNow() < entry.FreshUntil;

        private sealed record Entry(IReadOnlyList<string?> Codes, DateTimeOffset FreshUntil);
    }
}
