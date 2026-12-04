// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Logging;

namespace NuStreamDocs.Caching;

/// <summary>
/// Thread-safe size + age bounded LRU cache. <see cref="TryGet"/> evicts on read when an entry
/// exceeds <see cref="MaxAge"/>; a periodic <see cref="Compact"/> sweep drops untouched stale
/// entries.
/// </summary>
/// <typeparam name="TKey">Key type; equality compared.</typeparam>
/// <typeparam name="TValue">Value type held by the cache.</typeparam>
[System.Diagnostics.DebuggerDisplay("BoundedCache: {Capacity}")]
public sealed class BoundedCache<TKey, TValue>
    where TKey : notnull
{
    /// <summary>Synchronization root.</summary>
    private readonly Lock _gate = new();

    /// <summary>LRU recency list; Most-recently-used at the head.</summary>
    private readonly LinkedList<Entry> _order = [];

    /// <summary>Lookup from key to the order-list node holding the entry.</summary>
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _index;

    /// <summary>Wall-clock provider; injected so tests can substitute deterministic time.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Optional logger for eviction diagnostics; null suppresses logging.</summary>
    private readonly ILogger? _logger;

    /// <summary>Initializes a new instance of the <see cref="BoundedCache{TKey, TValue}"/> class.</summary>
    /// <param name="capacity">Maximum entry count. Must be positive.</param>
    /// <param name="maxAge">Maximum age before an entry is considered stale.</param>
    public BoundedCache(int capacity, in TimeSpan maxAge)
        : this(capacity, maxAge, null, null, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="BoundedCache{TKey, TValue}"/> class.</summary>
    /// <param name="capacity">Maximum entry count. Must be positive.</param>
    /// <param name="maxAge">Maximum age before an entry is considered stale.</param>
    /// <param name="equalityComparer">Optional comparer for <typeparamref name="TKey"/>.</param>
    /// <param name="timeProvider">Optional wall-clock provider; defaults to <see cref="TimeProvider.System"/>.</param>
    public BoundedCache(
        int capacity,
        in TimeSpan maxAge,
        IEqualityComparer<TKey>? equalityComparer,
        TimeProvider? timeProvider)
        : this(capacity, maxAge, equalityComparer, timeProvider, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="BoundedCache{TKey, TValue}"/> class.</summary>
    /// <param name="capacity">Maximum entry count. Must be positive.</param>
    /// <param name="maxAge">Maximum age before an entry is considered stale.</param>
    /// <param name="equalityComparer">Optional comparer for <typeparamref name="TKey"/>.</param>
    /// <param name="timeProvider">Optional wall-clock provider; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger; eviction events are emitted at debug level when supplied.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <c>maxAge &lt;= TimeSpan.Zero</c>.</exception>
    public BoundedCache(
        int capacity,
        in TimeSpan maxAge,
        IEqualityComparer<TKey>? equalityComparer,
        TimeProvider? timeProvider,
        ILogger? logger)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        if (maxAge <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAge), maxAge, "Max age must be positive.");
        }

        Capacity = capacity;
        MaxAge = maxAge;
        _index = [with(capacity, equalityComparer ?? EqualityComparer<TKey>.Default)];
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger;
    }

    /// <summary>Gets the configured capacity bound.</summary>
    public int Capacity { get; }

    /// <summary>Gets the configured per-entry age bound.</summary>
    public TimeSpan MaxAge { get; }

    /// <summary>Gets the current entry count.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _index.Count;
            }
        }
    }

    /// <summary>Inserts or replaces <paramref name="value"/> for <paramref name="key"/>.</summary>
    /// <param name="key">Cache key.</param>
    /// <param name="value">Value to store.</param>
    public void Set(TKey key, TValue value)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (_index.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
                existing.ValueRef.Value = value;
                existing.ValueRef.WriteTime = now;
                _order.AddFirst(existing);
                return;
            }

            var entry = new Entry(key, value, now);
            var tail = _index.Count == Capacity ? _order.Last : null;
            if (tail is null)
            {
                LinkedListNode<Entry> node = new(entry);
                _index.Add(key, node);
                _order.AddFirst(node);
                return;
            }

            _ = _index.Remove(tail.ValueRef.Key);
            _order.Remove(tail);
            _index.Add(key, tail);
            tail.Value = entry;
            _order.AddFirst(tail);

            if (_logger is not null)
            {
                LogInvokerHelper.Invoke(
                    _logger,
                    LogLevel.Debug,
                    1,
                    _index.Count,
                    static (l, removed, remaining) =>
                        CachingLoggingHelper.LogCacheEviction(l, "capacity", removed, remaining));
            }
        }
    }

    /// <summary>Tries to read the value for <paramref name="key"/>; evicts on age miss.</summary>
    /// <param name="key">Cache key.</param>
    /// <param name="value">Resolved value on success.</param>
    /// <returns>True when a fresh entry was found.</returns>
    public bool TryGet(TKey key, out TValue value)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (!_index.TryGetValue(key, out var node))
            {
                value = default!;
                return false;
            }

            if (now - node.ValueRef.WriteTime > MaxAge)
            {
                _order.Remove(node);
                _ = _index.Remove(key);
                value = default!;
                return false;
            }

            _order.Remove(node);
            _order.AddFirst(node);
            value = node.ValueRef.Value;
            return true;
        }
    }

    /// <summary>Removes <paramref name="key"/> if present.</summary>
    /// <param name="key">Cache key.</param>
    /// <returns>True when an entry was removed.</returns>
    public bool Remove(TKey key)
    {
        lock (_gate)
        {
            if (!_index.TryGetValue(key, out var node))
            {
                return false;
            }

            _order.Remove(node);
            _ = _index.Remove(key);
            return true;
        }
    }

    /// <summary>Evicts every entry older than <see cref="MaxAge"/> as of <paramref name="now"/>.</summary>
    /// <param name="now">Wall-clock instant to compare against.</param>
    /// <returns>Number of entries removed.</returns>
    public int Compact(in DateTimeOffset now)
    {
        var removed = 0;
        int remaining;
        lock (_gate)
        {
            // Reads change eviction order without changing when an entry expires.
            for (var node = _order.Last; node is not null;)
            {
                var previous = node.Previous;
                if (now - node.ValueRef.WriteTime > MaxAge)
                {
                    _ = _index.Remove(node.ValueRef.Key);
                    _order.Remove(node);
                    removed++;
                }

                node = previous;
            }

            remaining = _index.Count;
        }

        if (removed > 0 && _logger is not null)
        {
            LogInvokerHelper.Invoke(
                _logger,
                LogLevel.Debug,
                removed,
                remaining,
                static (l, r, rem) => CachingLoggingHelper.LogCacheEviction(l, "compact", r, rem));
        }

        return removed;
    }

    /// <summary>Drops every entry.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _order.Clear();
            _index.Clear();
        }
    }

    /// <summary>One bucket on the recency list.</summary>
    /// <param name="key">Cache key.</param>
    /// <param name="value">Value to cache.</param>
    /// <param name="writeTime">Time the entry was written.</param>
    private struct Entry(TKey key, TValue value, DateTimeOffset writeTime)
    {
        /// <summary>Gets the key that addresses this entry.</summary>
        public readonly TKey Key { get; } = key;

        /// <summary>Gets or sets the cached value.</summary>
        public TValue Value { get; set; } = value;

        /// <summary>Gets or sets the wall-clock time the entry was written.</summary>
        public DateTimeOffset WriteTime { get; set; } = writeTime;
    }
}
