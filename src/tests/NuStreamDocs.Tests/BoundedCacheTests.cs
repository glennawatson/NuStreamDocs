// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NuStreamDocs.Caching;

namespace NuStreamDocs.Tests;

/// <summary>Behavior tests for <c>BoundedCache{TKey, TValue}</c>.</summary>
public class BoundedCacheTests
{
    /// <summary>Pair Capacity used by the test cases.</summary>
    private const int PairCapacity = 2;

    /// <summary>Max Age Minutes used by the test cases.</summary>
    private const int MaxAgeMinutes = 10;

    /// <summary>Second Entry Value used by the test cases.</summary>
    private const int SecondEntryValue = 2;

    /// <summary>Third Entry Value used by the test cases.</summary>
    private const int ThirdEntryValue = 3;

    /// <summary>Cache Capacity used by the test cases.</summary>
    private const int CacheCapacity = 8;

    /// <summary>Max Age Seconds used by the test cases.</summary>
    private const int MaxAgeSeconds = 5;

    /// <summary>Expired Entry Value used by the test cases.</summary>
    private const int ExpiredEntryValue = 42;

    /// <summary>Expired Age Seconds used by the test cases.</summary>
    private const int ExpiredAgeSeconds = 6;

    /// <summary>Cached Value used by the test cases.</summary>
    private const int CachedValue = 7;

    /// <summary>Fresh Age Seconds used by the test cases.</summary>
    private const int FreshAgeSeconds = 2;

    /// <summary>Advance Interval Seconds used by the test cases.</summary>
    private const int AdvanceIntervalSeconds = 3;

    /// <summary>Expired Entry Count used by the test cases.</summary>
    private const int ExpiredEntryCount = 2;

    /// <summary>Separate capacity and compaction diagnostics expected in the same test.</summary>
    private const int ExpectedEvictionEvents = 2;

    /// <summary>Refresh Age Seconds used by the test cases.</summary>
    private const int RefreshAgeSeconds = 4;

    /// <summary>Updated Value used by the test cases.</summary>
    private const int UpdatedValue = 11;

    /// <summary>Small Cache Capacity used by the test cases.</summary>
    private const int SmallCacheCapacity = 4;

    /// <summary>Configured Capacity used by the test cases.</summary>
    private const int ConfiguredCapacity = 7;

    /// <summary>Configured Max Age Seconds used by the test cases.</summary>
    private const int ConfiguredMaxAgeSeconds = 13;

    /// <summary>Adding past <c>Capacity</c> evicts the least-recently-used entry.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EvictsLeastRecentlyUsedAtCapacity()
    {
        BoundedCache<string, int> cache = new(PairCapacity, TimeSpan.FromMinutes(MaxAgeMinutes));
        cache.Set("a", 1);
        cache.Set("b", SecondEntryValue);
        _ = cache.TryGet("a", out _); // touch a — b becomes LRU
        cache.Set("c", ThirdEntryValue);

        await Assert.That(cache.TryGet("a", out var a)).IsTrue();
        await Assert.That(a).IsEqualTo(1);
        await Assert.That(cache.TryGet("b", out _)).IsFalse();
        await Assert.That(cache.TryGet("c", out var c)).IsTrue();
        await Assert.That(c).IsEqualTo(ThirdEntryValue);
    }

    /// <summary>A read past <c>MaxAge</c> evicts the entry and reports a miss.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryGetEvictsAgedEntry()
    {
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        BoundedCache<string, int> cache = new(CacheCapacity, TimeSpan.FromSeconds(MaxAgeSeconds), null, time);
        cache.Set("k", ExpiredEntryValue);

        time.Advance(TimeSpan.FromSeconds(ExpiredAgeSeconds));
        await Assert.That(cache.TryGet("k", out _)).IsFalse();
        await Assert.That(cache.Count).IsEqualTo(0);
    }

    /// <summary>A fresh read returns the value and refreshes recency.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryGetReturnsFreshEntry()
    {
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        BoundedCache<string, int> cache = new(CacheCapacity, TimeSpan.FromSeconds(MaxAgeSeconds), null, time);
        cache.Set("k", CachedValue);
        time.Advance(TimeSpan.FromSeconds(FreshAgeSeconds));

        await Assert.That(cache.TryGet("k", out var v)).IsTrue();
        await Assert.That(v).IsEqualTo(CachedValue);
    }

    /// <summary><c>BoundedCache{TKey, TValue}.Compact</c> drops every aged entry.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CompactRemovesAgedEntries()
    {
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        BoundedCache<string, int> cache = new(CacheCapacity, TimeSpan.FromSeconds(MaxAgeSeconds), null, time);
        cache.Set("a", 1);
        cache.Set("b", SecondEntryValue);
        time.Advance(TimeSpan.FromSeconds(AdvanceIntervalSeconds));
        cache.Set("c", ThirdEntryValue); // newer

        time.Advance(TimeSpan.FromSeconds(AdvanceIntervalSeconds)); // a, b now > 5s old; c is 3s old
        var removed = cache.Compact(time.GetUtcNow());

        await Assert.That(removed).IsEqualTo(ExpiredEntryCount);
        await Assert.That(cache.Count).IsEqualTo(1);
        await Assert.That(cache.TryGet("c", out _)).IsTrue();
    }

    /// <summary>Reading an older item changes recency, not its expiration time.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CompactRemovesExpiredItemAfterARecentRead()
    {
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        BoundedCache<string, int> cache = new(PairCapacity, TimeSpan.FromSeconds(MaxAgeSeconds), null, time);
        cache.Set("older", 1);
        time.Advance(TimeSpan.FromSeconds(AdvanceIntervalSeconds));
        cache.Set("fresh", SecondEntryValue);
        await Assert.That(cache.TryGet("older", out _)).IsTrue();
        time.Advance(TimeSpan.FromSeconds(AdvanceIntervalSeconds));

        await Assert.That(cache.Compact(time.GetUtcNow())).IsEqualTo(1);
        await Assert.That(cache.Count).IsEqualTo(1);
        await Assert.That(cache.TryGet("fresh", out _)).IsTrue();
    }

    /// <summary>Aged entries are removed even when hits place them ahead of fresh entries.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CompactKeepsOnlyFreshEntries() =>
        Gen.Select(Gen.Int[1, 16], Gen.Int[1, 16]).Sample(
            static sample =>
            {
                var (older, newer) = sample;
                FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
                BoundedCache<int, int> cache = new(older + newer, TimeSpan.FromSeconds(MaxAgeSeconds), null, time);
                for (var key = 0; key < older; key++)
                {
                    cache.Set(key, key);
                }

                time.Advance(TimeSpan.FromSeconds(AdvanceIntervalSeconds));
                for (var key = older; key < older + newer; key++)
                {
                    cache.Set(key, key);
                }

                for (var key = 0; key < older; key++)
                {
                    _ = cache.TryGet(key, out _);
                }

                time.Advance(TimeSpan.FromSeconds(AdvanceIntervalSeconds));
                return cache.Compact(time.GetUtcNow()) == older && cache.Count == newer && cache.TryGet(older, out _);
            },
            iter: 256);

    /// <summary>Capacity eviction and compaction report why an entry was removed.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CapacityAndCompactionReportDistinctReasons()
    {
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        EvictionLogger logger = new();
        BoundedCache<int, int> cache = new(1, TimeSpan.FromSeconds(MaxAgeSeconds), null, time, logger);
        cache.Set(1, 1);
        cache.Set(SecondEntryValue, SecondEntryValue);
        time.Advance(TimeSpan.FromSeconds(ExpiredAgeSeconds));
        var compacted = cache.Compact(time.GetUtcNow());

        await Assert.That(compacted).IsEqualTo(1);
        await Assert.That(logger.Messages.Count).IsEqualTo(ExpectedEvictionEvents);
        await Assert.That(logger.Messages[0]).Contains("(capacity); 1 remaining");
        await Assert.That(logger.Messages[1]).Contains("(compact); 0 remaining");
        await Assert.That(logger.Fields[0]["Reason"]).IsEqualTo("capacity");
        await Assert.That(logger.Fields[0]["RemovedCount"]).IsEqualTo(1);
        await Assert.That(logger.Fields[0]["Remaining"]).IsEqualTo(1);
        await Assert.That(logger.Fields[1]["Reason"]).IsEqualTo("compact");
        await Assert.That(logger.Fields[1]["Remaining"]).IsEqualTo(0);
    }

    /// <summary><c>BoundedCache{TKey, TValue}.Set</c> on an existing key refreshes recency and timestamp.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SetRefreshesExistingEntry()
    {
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        BoundedCache<string, int> cache = new(PairCapacity, TimeSpan.FromSeconds(MaxAgeSeconds), null, time);
        cache.Set("a", 1);
        cache.Set("b", SecondEntryValue);
        time.Advance(TimeSpan.FromSeconds(RefreshAgeSeconds));
        cache.Set("a", UpdatedValue); // refresh a; b should now be LRU
        cache.Set("c", ThirdEntryValue); // pushes b out

        await Assert.That(cache.TryGet("b", out _)).IsFalse();
        await Assert.That(cache.TryGet("a", out var a)).IsTrue();
        await Assert.That(a).IsEqualTo(UpdatedValue);
    }

    /// <summary><c>BoundedCache{TKey, TValue}.Remove</c> drops the entry and reports success exactly once.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoveDropsEntry()
    {
        BoundedCache<string, int> cache = new(SmallCacheCapacity, TimeSpan.FromMinutes(1));
        cache.Set("a", 1);
        await Assert.That(cache.Remove("a")).IsTrue();
        await Assert.That(cache.Remove("a")).IsFalse();
        await Assert.That(cache.TryGet("a", out _)).IsFalse();
    }

    /// <summary>Constructor rejects non-positive capacity and age.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ConstructorRejectsInvalidArguments()
    {
        await Assert.That(static () => new BoundedCache<string, int>(0, TimeSpan.FromSeconds(1)))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(static () => new BoundedCache<string, int>(SmallCacheCapacity, TimeSpan.Zero))
            .Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Set and TryGet reject null keys.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NullKeyRejected()
    {
        BoundedCache<string, int> cache = new(PairCapacity, TimeSpan.FromMinutes(1));
        await Assert.That(() => cache.Set(null!, 1)).Throws<ArgumentNullException>();
        await Assert.That(() => cache.TryGet(null!, out _)).Throws<ArgumentNullException>();
        await Assert.That(() => cache.Remove(null!)).Throws<ArgumentNullException>();
    }

    /// <summary>TryGet on an empty cache returns false.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TryGetMissOnEmpty()
    {
        BoundedCache<string, int> cache = new(PairCapacity, TimeSpan.FromMinutes(1));
        await Assert.That(cache.TryGet("missing", out _)).IsFalse();
    }

    /// <summary>Compact on an empty cache returns 0 and does not touch state.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CompactOnEmptyReturnsZero()
    {
        BoundedCache<string, int> cache = new(PairCapacity, TimeSpan.FromMinutes(1));
        await Assert.That(cache.Compact(DateTimeOffset.UnixEpoch)).IsEqualTo(0);
    }

    /// <summary>Compact when nothing has aged returns 0 entries removed.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CompactWithFreshEntriesNoOp()
    {
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        BoundedCache<string, int> cache = new(CacheCapacity, TimeSpan.FromMinutes(MaxAgeMinutes), null, time);
        cache.Set("k", 1);
        await Assert.That(cache.Compact(time.GetUtcNow())).IsEqualTo(0);
        await Assert.That(cache.Count).IsEqualTo(1);
    }

    /// <summary>Clear drops every entry.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ClearEmptiesCache()
    {
        BoundedCache<string, int> cache = new(CacheCapacity, TimeSpan.FromMinutes(1));
        cache.Set("a", 1);
        cache.Set("b", SecondEntryValue);
        cache.Clear();
        await Assert.That(cache.Count).IsEqualTo(0);
        await Assert.That(cache.TryGet("a", out _)).IsFalse();
    }

    /// <summary>An explicit equality comparer routes lookups through the supplied comparer.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CustomComparerUsedForLookup()
    {
        BoundedCache<string, int> cache = new(SmallCacheCapacity, TimeSpan.FromMinutes(1), StringComparer.OrdinalIgnoreCase, null);
        cache.Set("Key", CachedValue);
        await Assert.That(cache.TryGet("KEY", out var v)).IsTrue();
        await Assert.That(v).IsEqualTo(CachedValue);
    }

    /// <summary>Capacity and MaxAge round-trip through their public properties.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PropertiesReflectConstructorArguments()
    {
        BoundedCache<string, int> cache = new(ConfiguredCapacity, TimeSpan.FromSeconds(ConfiguredMaxAgeSeconds));
        await Assert.That(cache.Capacity).IsEqualTo(ConfiguredCapacity);
        await Assert.That(cache.MaxAge).IsEqualTo(TimeSpan.FromSeconds(ConfiguredMaxAgeSeconds));
    }

    /// <summary>Records the formatted eviction diagnostics.</summary>
    private sealed class EvictionLogger : ILogger
    {
        /// <summary>Gets the recorded diagnostics.</summary>
        public List<string> Messages { get; } = [];

        /// <summary>Gets the structured fields for each diagnostic.</summary>
        public List<Dictionary<string, object?>> Fields { get; } = [];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => logLevel is LogLevel.Debug;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            Messages.Add(formatter(state, exception));
            var fields = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
            var captured = new Dictionary<string, object?>(fields.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> field in (System.Collections.IEnumerable)fields)
            {
                captured.Add(field.Key, field.Value);
            }

            Fields.Add(captured);
        }
    }
}
