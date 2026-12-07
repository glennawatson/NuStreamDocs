// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Autorefs;

/// <summary>Thread-safe map of cross-document reference IDs to the page URL and anchor fragment that own them.</summary>
[System.Diagnostics.DebuggerDisplay("AutorefsRegistry: {Count}")]
public sealed class AutorefsRegistry
{
    /// <summary>Maximum number of distinct IDs retained in the compact table.</summary>
    internal const int CompactEntryLimit = 64;

    /// <summary>Capacity marker for registries that have no explicit size hint.</summary>
    private const int AdaptiveCapacity = -1;

    /// <summary>Entry count marker for an index that supports concurrent writes without the gate.</summary>
    private const int ConcurrentWrites = -1;

    /// <summary>Starting capacity for a registry that outgrows the compact table.</summary>
    private const int PromotedCapacity = 16_384;

    /// <summary>Initial bucket count for a compact table with a handful of anchors.</summary>
    private const int CompactInitialCapacity = 7;

    /// <summary>Default concurrency level for the underlying dictionary.</summary>
    private static readonly int DefaultConcurrencyLevel = Environment.ProcessorCount;

    /// <summary>Explicit capacity hint, or the marker for a registry that sizes itself.</summary>
    private readonly int _initialCapacity;

    /// <summary>Serializes writes while the index can still change tables.</summary>
    private Lock? _initializationGate;

    /// <summary>Anchor index keyed on UTF-8 ID bytes.</summary>
    private ConcurrentDictionary<byte[], Anchor>? _anchors;

    /// <summary>Distinct ID count while compact, or the marker for the concurrent table.</summary>
    private int _compactCount;

    /// <summary>Initializes a new instance of the <see cref="AutorefsRegistry"/> class without a size hint.</summary>
    public AutorefsRegistry() => _initialCapacity = AdaptiveCapacity;

    /// <summary>Initializes a new instance of the <see cref="AutorefsRegistry"/> class sized for <paramref name="initialCapacity"/> entries.</summary>
    /// <param name="initialCapacity">Expected entry count.</param>
    public AutorefsRegistry(int initialCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);
        _initialCapacity = initialCapacity;
    }

    /// <summary>Gets the current entry count.</summary>
    public int Count => Volatile.Read(ref _anchors)?.Count ?? 0;

    /// <summary>Registers an ID against a page URL and fragment.</summary>
    /// <param name="id">UTF-8 reference ID bytes.</param>
    /// <param name="pageRelativeUrlBytes">UTF-8 page-relative URL bytes; the array reference is stored directly and must not be mutated after the call.</param>
    /// <param name="fragment">UTF-8 fragment bytes without the leading <c>#</c>; pass an empty span for whole-page references.</param>
    /// <exception cref="ArgumentException">Thrown when <c>id.IsEmpty</c>.</exception>
    public void Register(ReadOnlySpan<byte> id, byte[] pageRelativeUrlBytes, ReadOnlySpan<byte> fragment)
    {
        if (id.IsEmpty)
        {
            throw new ArgumentException("id must be non-empty.", nameof(id));
        }

        if (Volatile.Read(ref _compactCount) is ConcurrentWrites)
        {
            _anchors!.AsUtf8Lookup()[id] = new(pageRelativeUrlBytes, ResolveFragment(id, fragment));
            return;
        }

        RegisterUntilConcurrent(this, id, pageRelativeUrlBytes, fragment);
    }

    /// <summary>Resolves an ID and writes the UTF-8 URL bytes into <paramref name="writer"/>.</summary>
    /// <param name="id">UTF-8 reference ID bytes.</param>
    /// <param name="writer">Sink for the resolved URL bytes; left untouched on a miss.</param>
    /// <returns>True when the ID was registered.</returns>
    public bool TryResolveInto(ReadOnlySpan<byte> id, IBufferWriter<byte> writer)
    {
        var anchors = Volatile.Read(ref _anchors);
        if (anchors is null || !anchors.AsUtf8Lookup().TryGetValue(id, out var storedId, out var anchor))
        {
            return false;
        }

        anchor.WriteInto(writer, storedId);
        return true;
    }

    /// <summary>Resolves an ID to its full URL as a UTF-8 byte array.</summary>
    /// <param name="id">UTF-8 reference ID bytes.</param>
    /// <param name="url">Resolved UTF-8 URL bytes on success; empty array on miss.</param>
    /// <returns>True when the ID was registered.</returns>
    public bool TryResolve(ReadOnlySpan<byte> id, out byte[] url)
    {
        var anchors = Volatile.Read(ref _anchors);
        if (anchors is null || !anchors.AsUtf8Lookup().TryGetValue(id, out var storedId, out var anchor))
        {
            url = [];
            return false;
        }

        url = anchor.ComposeUrl(storedId);
        return true;
    }

    /// <summary>Drops every registered entry.</summary>
    public void Clear()
    {
        if (Volatile.Read(ref _compactCount) is ConcurrentWrites)
        {
            _anchors!.Clear();
            return;
        }

        if (Volatile.Read(ref _anchors) is not null)
        {
            ClearDuringInitialization(this);
        }
    }

    /// <summary>Snapshots the registry into a fresh <c>(id, url)</c> array; order is unspecified.</summary>
    /// <returns>A fresh snapshot array.</returns>
    public (byte[] Id, byte[] Url)[] Snapshot()
    {
        // ToArray takes the count and copies the entries under the same locks.
        var kvs = Volatile.Read(ref _anchors)?.ToArray() ?? [];
        var result = new (byte[] Id, byte[] Url)[kvs.Length];
        for (var i = 0; i < kvs.Length; i++)
        {
            var (id, anchor) = kvs[i];
            result[i] = (id, anchor.ComposeUrl(id));
        }

        return result;
    }

    /// <summary>Captures references with each page URL and optional fragment kept separate.</summary>
    /// <returns>An unordered, read-only snapshot of the registered references.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReferenceSnapshot CaptureReferences() => new(this);

    /// <summary>Registers a batch of whole-page references in the supplied order.</summary>
    /// <param name="references">Nonempty IDs and their URLs. The registry takes ownership of the byte arrays; the caller must not mutate them.</param>
    /// <exception cref="ArgumentException">An ID is empty.</exception>
    /// <exception cref="ArgumentNullException">An ID or URL array is null.</exception>
    public void RegisterOwnedPages(ReadOnlySpan<(byte[] Id, byte[] Url)> references)
    {
        for (var i = 0; i < references.Length; i++)
        {
            var (id, url) = references[i];
            ArgumentNullException.ThrowIfNull(id);
            ArgumentNullException.ThrowIfNull(url);
            if (id.Length is 0)
            {
                throw new ArgumentException("Reference IDs must be nonempty.", nameof(references));
            }
        }

        PrepareForImport(this, references.Length);
        for (var i = 0; i < references.Length; i++)
        {
            var (id, url) = references[i];
            RegisterOwnedReference(this, id, url);
        }
    }

    /// <summary>Prepares an unsized registry for a batch of known references.</summary>
    /// <param name="registry">Registry that will receive the batch.</param>
    /// <param name="entryCount">Number of references in the batch, including any duplicates.</param>
    internal static void PrepareForImport(AutorefsRegistry registry, int entryCount)
    {
        if (entryCount > CompactEntryLimit && registry._initialCapacity is AdaptiveCapacity
                                           && Volatile.Read(ref registry._compactCount) is not ConcurrentWrites)
        {
            PrepareUntilConcurrent(registry, entryCount);
        }
    }

    /// <summary>Prepares a registry whose caller has not yet observed a concurrent table.</summary>
    /// <param name="registry">Unsized registry that will receive the batch.</param>
    /// <param name="entryCount">Number of references in the batch.</param>
    internal static void PrepareUntilConcurrent(AutorefsRegistry registry, int entryCount)
    {
        lock (LazyInitializer.EnsureInitialized(ref registry._initializationGate))
        {
            if (registry._compactCount is not ConcurrentWrites)
            {
                var capacity = checked(entryCount + registry._compactCount);
                PublishConcurrentTable(registry, CreateConcurrentTable(registry._anchors, capacity));
            }
        }
    }

    /// <summary>Registers a whole-page reference by taking ownership of its parsed ID and URL.</summary>
    /// <param name="registry">Registry that will receive the reference.</param>
    /// <param name="id">Nonempty UTF-8 ID that the caller must not mutate after registration.</param>
    /// <param name="url">UTF-8 URL that the caller must not mutate after registration.</param>
    internal static void RegisterOwnedReference(AutorefsRegistry registry, byte[] id, byte[] url)
    {
        Anchor anchor = new(url, null);
        if (Volatile.Read(ref registry._compactCount) is ConcurrentWrites)
        {
            registry._anchors![id] = anchor;
            return;
        }

        RegisterUntilConcurrent(registry, id, anchor, id);
    }

    /// <summary>Registers an anchor when the caller has not yet observed a concurrent table.</summary>
    /// <param name="registry">Registry to update.</param>
    /// <param name="id">Nonempty UTF-8 reference ID.</param>
    /// <param name="pageRelativeUrlBytes">Stable UTF-8 page URL.</param>
    /// <param name="fragment">UTF-8 fragment without the leading <c>#</c>.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void RegisterUntilConcurrent(AutorefsRegistry registry, ReadOnlySpan<byte> id, byte[] pageRelativeUrlBytes, ReadOnlySpan<byte> fragment) =>
        RegisterUntilConcurrent(registry, id, new(pageRelativeUrlBytes, ResolveFragment(id, fragment)), null);

    /// <summary>Clears the registry when the caller has not yet observed a concurrent table.</summary>
    /// <param name="registry">Registry that has published its first table.</param>
    internal static void ClearDuringInitialization(AutorefsRegistry registry)
    {
        lock (LazyInitializer.EnsureInitialized(ref registry._initializationGate))
        {
            registry._anchors!.Clear();
            if (registry._compactCount is not ConcurrentWrites)
            {
                registry._compactCount = 0;
            }
        }
    }

    /// <summary>Writes a resolved URL and captures the same target for diagnostics.</summary>
    /// <param name="id">UTF-8 reference ID.</param>
    /// <param name="writer">Destination for the URL bytes, left untouched on a miss.</param>
    /// <param name="targetPath">The decoded URL on success.</param>
    /// <returns>True when the ID was registered.</returns>
    internal bool TryResolveIntoWithDiagnostic(ReadOnlySpan<byte> id, IBufferWriter<byte> writer, out ApiCompatString targetPath)
    {
        var anchors = Volatile.Read(ref _anchors);
        if (anchors is null || !anchors.AsUtf8Lookup().TryGetValue(id, out var storedId, out var anchor))
        {
            targetPath = default;
            return false;
        }

        targetPath = anchor.WriteIntoAndDecode(writer, storedId);
        return true;
    }

    /// <summary>Registers a borrowed or owned ID when the caller has not yet observed a concurrent table.</summary>
    /// <param name="registry">Registry to update.</param>
    /// <param name="id">Nonempty UTF-8 reference ID.</param>
    /// <param name="anchor">Anchor for the ID.</param>
    /// <param name="ownedId">Owned array for the same ID, if any.</param>
    private static void RegisterUntilConcurrent(AutorefsRegistry registry, ReadOnlySpan<byte> id, Anchor anchor, byte[]? ownedId)
    {
        lock (LazyInitializer.EnsureInitialized(ref registry._initializationGate))
        {
            if (registry._compactCount is not ConcurrentWrites)
            {
                if (registry._initialCapacity is AdaptiveCapacity)
                {
                    RegisterInCompactTable(registry, id, anchor, ownedId);
                    return;
                }

                PublishConcurrentTable(registry, new(DefaultConcurrencyLevel, registry._initialCapacity, ByteArrayComparer.Instance));
            }
        }

        StoreAnchor(registry._anchors!, id, anchor, ownedId);
    }

    /// <summary>Publishes a registration and replaces the compact table if it is full.</summary>
    /// <param name="registry">Registry protected by its initialization gate.</param>
    /// <param name="id">Nonempty UTF-8 reference ID.</param>
    /// <param name="anchor">Anchor for the ID.</param>
    /// <param name="ownedId">Owned array for the same ID, if any.</param>
    private static void RegisterInCompactTable(AutorefsRegistry registry, ReadOnlySpan<byte> id, Anchor anchor, byte[]? ownedId)
    {
        var table = registry._anchors;
        if (table is null)
        {
            // The gate already serializes compact writes, so this table needs only one stripe.
            table = new(1, CompactInitialCapacity, ByteArrayComparer.Instance);
            Volatile.Write(ref registry._anchors, table);
        }

        var lookup = table.AsUtf8Lookup();
        if (registry._compactCount < CompactEntryLimit)
        {
            var added = ownedId is null ? lookup.TryAdd(id, anchor) : table.TryAdd(ownedId, anchor);
            if (added)
            {
                registry._compactCount++;
            }
            else
            {
                StoreAnchor(table, id, anchor, ownedId);
            }

            return;
        }

        if (lookup.ContainsKey(id))
        {
            StoreAnchor(table, id, anchor, ownedId);
            return;
        }

        // Fill the replacement before publishing it. In-flight readers can finish on the old table.
        var expanded = CreateConcurrentTable(table, PromotedCapacity);
        StoreAnchor(expanded, id, anchor, ownedId);
        PublishConcurrentTable(registry, expanded);
    }

    /// <summary>Updates a stored anchor or adds the ID with its initial anchor.</summary>
    /// <param name="table">Index to update.</param>
    /// <param name="id">Nonempty UTF-8 reference ID.</param>
    /// <param name="anchor">Anchor for the ID.</param>
    /// <param name="ownedId">Owned array for the same ID, if any.</param>
    private static void StoreAnchor(ConcurrentDictionary<byte[], Anchor> table, ReadOnlySpan<byte> id, Anchor anchor, byte[]? ownedId)
    {
        if (ownedId is not null)
        {
            table[ownedId] = anchor;
            return;
        }

        table.AsUtf8Lookup()[id] = anchor;
    }

    /// <summary>Creates an index that preserves the anchors from a compact table.</summary>
    /// <param name="compactTable">Compact table protected against concurrent writes, or null before the first entry.</param>
    /// <param name="capacity">Expected number of entries in the resulting index.</param>
    /// <returns>An index ready for concurrent writes.</returns>
    private static ConcurrentDictionary<byte[], Anchor> CreateConcurrentTable(ConcurrentDictionary<byte[], Anchor>? compactTable, int capacity)
    {
        ConcurrentDictionary<byte[], Anchor> expanded = new(DefaultConcurrencyLevel, capacity, ByteArrayComparer.Instance);
        if (compactTable is not null)
        {
            foreach (var (key, anchor) in compactTable)
            {
                _ = expanded.TryAdd(key, anchor);
            }
        }

        return expanded;
    }

    /// <summary>Publishes the table for regular concurrent writes.</summary>
    /// <param name="registry">Registry protected by its initialization gate.</param>
    /// <param name="table">Table that will no longer be replaced.</param>
    private static void PublishConcurrentTable(AutorefsRegistry registry, ConcurrentDictionary<byte[], Anchor> table)
    {
        Volatile.Write(ref registry._anchors, table);
        Volatile.Write(ref registry._compactCount, ConcurrentWrites);
    }

    /// <summary>Resolves the fragment byte storage for a register call.</summary>
    /// <param name="id">UTF-8 reference ID bytes.</param>
    /// <param name="fragment">Fragment span supplied by the caller.</param>
    /// <returns>Null for no fragment, an empty array to reuse the ID, or the separate fragment bytes.</returns>
    private static byte[]? ResolveFragment(ReadOnlySpan<byte> id, ReadOnlySpan<byte> fragment)
    {
        if (fragment.IsEmpty)
        {
            return null;
        }

        return fragment.SequenceEqual(id) ? [] : [.. fragment];
    }

    /// <summary>An unordered, read-only snapshot of references captured from a registry.</summary>
    [System.Diagnostics.DebuggerDisplay("ReferenceSnapshot: {Count}")]
    public readonly record struct ReferenceSnapshot
    {
        /// <summary>Entries captured at the same instant, or null for a default snapshot.</summary>
        private readonly KeyValuePair<byte[], Anchor>[]? _entries;

        /// <summary>Initializes a new instance of the <see cref="ReferenceSnapshot"/> struct.</summary>
        /// <param name="registry">Registry to snapshot.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ReferenceSnapshot(AutorefsRegistry registry) => _entries = Volatile.Read(ref registry._anchors)?.ToArray();

        /// <summary>Gets the number of captured references.</summary>
        public int Count => _entries?.Length ?? 0;

        /// <summary>Gets the ID, page URL, and fragment for a captured reference.</summary>
        /// <param name="index">Zero-based position in this snapshot.</param>
        /// <returns>The captured reference. A page link has an empty fragment.</returns>
        public (ReadOnlyMemory<byte> Id, ReadOnlyMemory<byte> PageUrl, ReadOnlyMemory<byte> Fragment) this[int index]
        {
            get
            {
                var (id, anchor) = (_entries ?? [])[index];
                return (id, anchor.PageUrl, anchor.Fragment is [] ? id : anchor.Fragment);
            }
        }
    }

    /// <summary>Stored anchor — page URL plus optional fragment.</summary>
    /// <param name="PageUrl">UTF-8 page-relative URL.</param>
    /// <param name="Fragment">UTF-8 fragment, empty to use the ID or null for a whole-page reference.</param>
    private readonly record struct Anchor(byte[] PageUrl, byte[]? Fragment)
    {
        /// <summary>Writes the composed URL (<c>page</c> or <c>page#fragment</c>) into <paramref name="writer"/> as UTF-8.</summary>
        /// <param name="writer">UTF-8 sink.</param>
        /// <param name="id">Stored reference ID.</param>
        public void WriteInto(IBufferWriter<byte> writer, ReadOnlySpan<byte> id)
        {
            Utf8StringWriter.Write(writer, PageUrl);
            if (Fragment is null)
            {
                return;
            }

            Utf8StringWriter.WriteByte(writer, (byte)'#');
            Utf8StringWriter.Write(writer, Fragment.Length is 0 ? id : Fragment);
        }

        /// <summary>Writes the URL and returns its decoded text for logging.</summary>
        /// <param name="writer">Destination for the original UTF-8 bytes.</param>
        /// <param name="id">Stored reference ID.</param>
        /// <returns>The URL with replacement characters for malformed UTF-8.</returns>
        public ApiCompatString WriteIntoAndDecode(IBufferWriter<byte> writer, ReadOnlySpan<byte> id)
        {
            var pageUrl = PageUrl.AsSpan();
            var fragment = Fragment is [] ? id : Fragment.AsSpan();
            var length = checked(pageUrl.Length + (Fragment is null ? 0 : 1 + fragment.Length));
            var target = writer.GetSpan(length)[..length];
            pageUrl.CopyTo(target);
            if (Fragment is not null)
            {
                target[pageUrl.Length] = (byte)'#';
                fragment.CopyTo(target[(pageUrl.Length + 1)..]);
            }

            // Advance invalidates the span. Decode the exact bytes before committing them.
            ApiCompatString targetPath = Encoding.UTF8.GetString(target);
            writer.Advance(length);
            return targetPath;
        }

        /// <summary>Composes the stored URL into <c>page</c> or <c>page#fragment</c> form.</summary>
        /// <param name="id">Stored reference ID.</param>
        /// <returns>Composed URL.</returns>
        public byte[] ComposeUrl(ReadOnlySpan<byte> id) => Fragment is null
            ? PageUrl
            : Utf8Concat.Concat(PageUrl, "#"u8, Fragment.Length is 0 ? id : Fragment);
    }
}
