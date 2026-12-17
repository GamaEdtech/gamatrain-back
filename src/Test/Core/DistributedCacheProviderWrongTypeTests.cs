namespace GamaEdtech.Test.Core
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;

    using GamaEdtech.Common.Caching;

    using Microsoft.Extensions.Caching.Distributed;
    using Microsoft.Extensions.Caching.StackExchangeRedis;
    using Microsoft.Extensions.Options;

    using StackExchange.Redis;

    using Xunit;

    /// <summary>
    /// A cache key holding another type than the hash <see cref="RedisCache"/> keeps (production, 2026-12-16: every read failed
    /// with WRONGTYPE until the cache was flushed) is deleted and treated as a miss or written again, instead of failing each time.
    /// </summary>
    public class DistributedCacheProviderWrongTypeTests
    {
        private const string Instance = "Test";

        [Fact]
        public async Task AWrongTypeKeyIsDeletedAndRebuiltOnRead()
        {
            var (provider, cache, deleted) = Create();
            _ = cache.WrongType.Add("Key");

            var value = await provider.GetAsync<string>("Key", () => Task.FromResult<string?>("fresh"));

            Assert.Equal("fresh", value);
            Assert.Equal(["TestKey"], deleted);
            Assert.Equal("fresh", await provider.GetAsync<string>("Key"));
        }

        [Fact]
        public async Task AWrongTypeKeyIsReadAsAMissWithoutAFactory()
        {
            var (provider, cache, deleted) = Create();
            _ = cache.WrongType.Add("Key");

            Assert.False(await provider.GetAsync<bool>("Key"));
            Assert.Equal(["TestKey"], deleted);
        }

        [Fact]
        public async Task AWrongTypeKeyIsDeletedAndWrittenOnSet()
        {
            var (provider, cache, deleted) = Create();
            _ = cache.WrongType.Add("Key");

            await provider.SetAsync("Key", 5);

            Assert.Equal(["TestKey"], deleted);
            Assert.Equal(5, await provider.GetAsync<int>("Key"));
        }

        [Fact]
        public async Task OtherServerErrorsStillFail()
        {
            var (provider, cache, deleted) = Create();
            cache.OtherError = true;

            _ = await Assert.ThrowsAsync<RedisServerException>(() => provider.GetAsync<string>("Key"));
            Assert.Empty(deleted);
        }

        private static (DistributedCacheProvider Provider, FakeCache Cache, List<string> Deleted) Create()
        {
            var cache = new FakeCache();
            var deleted = new List<string>();
            var database = DispatchProxy.Create<IDatabase, FakeProxy>();
            ((FakeProxy)(object)database).Handler = (method, args) =>
            {
                if (method.Name is nameof(IDatabase.KeyDeleteAsync) or nameof(IDatabase.KeyDelete))
                {
                    var key = ((RedisKey)args![0]!).ToString();
                    deleted.Add(key);
                    _ = cache.WrongType.Remove(key[Instance.Length..]);
                    object result = true;
                    return method.Name == nameof(IDatabase.KeyDeleteAsync) ? Task.FromResult(true) : result;
                }

                throw new NotSupportedException(method.Name);
            };
#pragma warning disable CA2000 // A fake connection: nothing to dispose.
            var connection = DispatchProxy.Create<IConnectionMultiplexer, FakeProxy>();
#pragma warning restore CA2000
            ((FakeProxy)(object)connection).Handler = (method, _) => method.Name == nameof(IConnectionMultiplexer.GetDatabase)
                ? database
                : throw new NotSupportedException(method.Name);

            var provider = new DistributedCacheProvider(cache, new Lazy<IConnectionMultiplexer>(connection),
                Options.Create(new RedisCacheOptions { InstanceName = Instance }));
            return (provider, cache, deleted);
        }

#pragma warning disable CA1852 // DispatchProxy needs an inheritable type.
        public class FakeProxy : DispatchProxy
#pragma warning restore CA1852
        {
            public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = (method, _) => throw new NotSupportedException(method.Name);

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
        }

        private sealed class FakeCache : IDistributedCache
        {
            private readonly Dictionary<string, byte[]> values = [];

            public HashSet<string> WrongType { get; } = [];

            public bool OtherError { get; set; }

            public byte[]? Get(string key)
            {
                Check(key);
                return values.GetValueOrDefault(key);
            }

            public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult(Get(key));

            public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
            {
                Check(key);
                values[key] = value;
            }

            public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
            {
                Set(key, value, options);
                return Task.CompletedTask;
            }

            public void Refresh(string key) => throw new NotSupportedException();

            public Task RefreshAsync(string key, CancellationToken token = default) => throw new NotSupportedException();

            public void Remove(string key) => values.Remove(key);

            public Task RemoveAsync(string key, CancellationToken token = default)
            {
                _ = values.Remove(key);
                return Task.CompletedTask;
            }

            private void Check(string key)
            {
                if (OtherError)
                {
                    throw new RedisServerException("ERR something else");
                }

                if (WrongType.Contains(key))
                {
                    throw new RedisServerException("WRONGTYPE Operation against a key holding the wrong kind of value.");
                }
            }
        }
    }
}
