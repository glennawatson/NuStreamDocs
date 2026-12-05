// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Logging;

namespace NuStreamDocs.Caching;

/// <summary>
/// Collection of <see cref="ManifestEntry"/> records persisted between builds and consulted at the
/// start of each build to skip unchanged pages. Stored as UTF-8 JSON under the output root.
/// </summary>
[System.Diagnostics.DebuggerDisplay("BuildManifest: {Count}")]
public sealed class BuildManifest
{
    /// <summary>Schema version emitted in the JSON document; bumped on breaking changes.</summary>
    private const int SchemaVersion = 2;

    /// <summary>Flat and directory URL shapes recorded by manifests without an output inventory.</summary>
    private const int LegacyOutputShapeCount = 2;

    /// <summary>Raw SHA-256 fingerprint bytes of the pipeline that produced these entries.</summary>
    private readonly byte[] _buildFingerprint;

    /// <summary>Relative-path → entry lookup, frozen for read-mostly access.</summary>
    private Dictionary<FilePath, ManifestEntry> _entries;

    /// <summary>Rendered files owned by the preceding successful build.</summary>
    private FilePath[] _outputPaths = [];

    /// <summary>Initializes a new instance of the <see cref="BuildManifest"/> class.</summary>
    /// <param name="entries">Entries to seed the manifest with.</param>
    /// <param name="buildFingerprint">Fingerprint of the pipeline that produced <paramref name="entries"/>.</param>
    private BuildManifest(Dictionary<FilePath, ManifestEntry> entries, byte[] buildFingerprint)
    {
        _entries = entries;
        _buildFingerprint = buildFingerprint;
    }

    /// <summary>Gets the file name written under the output root.</summary>
    public static string FileName => ".nustreamdocs.manifest.json";

    /// <summary>Gets the number of entries currently tracked.</summary>
    public int Count => _entries.Count;

    /// <summary>Returns an empty manifest.</summary>
    /// <returns>A manifest with no entries.</returns>
    public static BuildManifest Empty() =>
        new(EmptyCollections.DictionaryFor<FilePath, ManifestEntry>(), []);

    /// <summary>Returns an empty manifest bound to <paramref name="buildFingerprint"/>.</summary>
    /// <param name="buildFingerprint">Current pipeline fingerprint bytes.</param>
    /// <returns>A manifest with no tracked entries.</returns>
    public static BuildManifest Empty(byte[] buildFingerprint) =>
        new(EmptyCollections.DictionaryFor<FilePath, ManifestEntry>(), buildFingerprint);

    /// <summary>Loads the manifest from <paramref name="outputRoot"/>; returns an empty manifest when no file exists or it cannot be parsed.</summary>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded manifest.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask<BuildManifest> LoadAsync(
        in DirectoryPath outputRoot,
        in CancellationToken cancellationToken) =>
        LoadAsync(outputRoot, cancellationToken, null);

    /// <summary>Loads the manifest and rejects it when its build fingerprint differs from <paramref name="buildFingerprint"/>.</summary>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="buildFingerprint">Current pipeline fingerprint.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded manifest, or an empty manifest on a fingerprint mismatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask<BuildManifest> LoadAsync(
        in DirectoryPath outputRoot,
        byte[] buildFingerprint,
        in CancellationToken cancellationToken) =>
        LoadAsync(outputRoot, buildFingerprint, cancellationToken, null);

    /// <summary>Loads the manifest from <paramref name="outputRoot"/> with an optional logger; returns an empty manifest when no file exists or it cannot be parsed.</summary>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="logger">Optional logger; pass <see langword="null"/> to silence diagnostics.</param>
    /// <returns>The loaded manifest.</returns>
    /// <exception cref="ArgumentException">Thrown when <c>outputRoot.IsEmpty</c>.</exception>
    public static async ValueTask<BuildManifest> LoadAsync(
        DirectoryPath outputRoot,
        CancellationToken cancellationToken,
        ILogger? logger)
    {
        if (outputRoot.IsEmpty)
        {
            throw new ArgumentException("Output root must be non-empty.", nameof(outputRoot));
        }

        var log = logger ?? NullLogger.Instance;
        var path = Path.Combine(outputRoot, FileName);
        if (!File.Exists(path))
        {
            return Empty();
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            var manifest = Parse(bytes, cancellationToken);
            manifest._outputPaths = ResolveLegacyOutputs(manifest, outputRoot);
            CachingLoggingHelper.LogManifestLoaded(log, path, manifest.Count);
            return manifest;
        }
        catch (JsonException)
        {
            // Corrupt manifest — fall back to a full rebuild rather than fail.
            return Empty();
        }
    }

    /// <summary>Loads the manifest with an expected pipeline fingerprint.</summary>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="buildFingerprint">Current pipeline fingerprint.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="logger">Optional logger; pass <see langword="null"/> to silence diagnostics.</param>
    /// <returns>The loaded manifest when the fingerprint matches; otherwise an empty manifest.</returns>
    public static async ValueTask<BuildManifest> LoadAsync(
        DirectoryPath outputRoot,
        byte[] buildFingerprint,
        CancellationToken cancellationToken,
        ILogger? logger)
    {
        var manifest = await LoadAsync(outputRoot, cancellationToken, logger).ConfigureAwait(false);
        return manifest._buildFingerprint.AsSpan().SequenceEqual(buildFingerprint)
            ? manifest
            : new(EmptyCollections.DictionaryFor<FilePath, ManifestEntry>(), buildFingerprint) { _outputPaths = manifest._outputPaths };
    }

    /// <summary>Looks up an entry by relative path.</summary>
    /// <param name="relativePath">Relative path key.</param>
    /// <param name="entry">Found entry on success.</param>
    /// <returns>True when an entry was found.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGet(in FilePath relativePath, out ManifestEntry entry) =>
        _entries.TryGetValue(relativePath, out entry);

    /// <summary>Replaces the entries with <paramref name="updated"/>.</summary>
    /// <param name="updated">Right-sized array of entries to store.</param>
    public void Replace(ManifestEntry[] updated) => _entries = ManifestIndex.Build(updated);

    /// <summary>Replaces the entries from a snapshot of <paramref name="updated"/> without consuming the queue.</summary>
    /// <param name="updated">Queue of fresh entries. The last entry for each path wins.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="updated"/> is null.</exception>
    public void Replace(ConcurrentQueue<ManifestEntry> updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        var count = updated.Count;
        if (count == 0)
        {
            _entries = EmptyCollections.DictionaryFor<FilePath, ManifestEntry>();
            return;
        }

        Dictionary<FilePath, ManifestEntry> indexed = [with(count)];
        foreach (var entry in updated)
        {
            indexed[entry.RelativePath] = entry;
        }

        _entries = indexed;
    }

    /// <summary>Persists the manifest under <paramref name="outputRoot"/>.</summary>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file is written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task SaveAsync(in DirectoryPath outputRoot, in CancellationToken cancellationToken) =>
        SaveAsync(outputRoot, cancellationToken, null);

    /// <summary>Persists the manifest under <paramref name="outputRoot"/> with an optional logger.</summary>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="logger">Optional logger; pass <see langword="null"/> to silence diagnostics.</param>
    /// <returns>A task that completes when the file is written.</returns>
    /// <exception cref="ArgumentException">Thrown when <c>outputRoot.IsEmpty</c>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task SaveAsync(DirectoryPath outputRoot, CancellationToken cancellationToken, ILogger? logger) =>
        SaveAsync(outputRoot, cancellationToken, logger, null);

    /// <summary>Parses the manifest from a UTF-8 JSON byte buffer.</summary>
    /// <param name="utf8">UTF-8 JSON bytes.</param>
    /// <param name="cancellationToken">Cancellation for parsing the manifest.</param>
    /// <returns>The parsed manifest, or an empty manifest on a schema mismatch.</returns>
    internal static BuildManifest Parse(ReadOnlyMemory<byte> utf8, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var doc = JsonDocument.Parse(utf8);

        if (!TryReadDocument(doc.RootElement, out var buildFingerprint, out var entries))
        {
            return Empty();
        }

        var outputPaths = ReadOutputPaths(doc.RootElement, cancellationToken);
        return new(ReadEntries(entries, cancellationToken), buildFingerprint) { _outputPaths = outputPaths };
    }

    /// <summary>Writes the indexed entries or the pipeline's completed pages in completion order.</summary>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="cancellationToken">Cancellation for writing the manifest.</param>
    /// <param name="logger">Optional diagnostic logger.</param>
    /// <param name="completedPages">Owned queue of unique entries after all workers have finished, or null to persist the index.</param>
    /// <returns>A task that completes when the file is written.</returns>
    /// <exception cref="ArgumentException">Thrown when <c>outputRoot.IsEmpty</c>.</exception>
    internal async Task SaveAsync(
        DirectoryPath outputRoot,
        CancellationToken cancellationToken,
        ILogger? logger,
        ConcurrentQueue<ManifestEntry>? completedPages)
    {
        if (outputRoot.IsEmpty)
        {
            throw new ArgumentException("Output root must be non-empty.", nameof(outputRoot));
        }

        _ = Directory.CreateDirectory(outputRoot);

        var log = logger ?? NullLogger.Instance;
        var path = Path.Combine(outputRoot, FileName);
        await using var stream = File.Create(path);
        await using Utf8JsonWriter writer = new(stream);
        writer.WriteStartObject();
        writer.WriteNumber("schema"u8, SchemaVersion);
        writer.WriteBase64String("build"u8, _buildFingerprint);

        writer.WritePropertyName("entries"u8);
        writer.WriteStartArray();
        var count = 0;
        if (completedPages is null)
        {
            foreach (var pair in _entries)
            {
                WriteEntry(writer, pair.Value);
            }

            count = _entries.Count;
        }
        else
        {
            while (completedPages.TryDequeue(out var entry))
            {
                WriteEntry(writer, entry);
                count++;
            }
        }

        writer.WriteEndArray();
        writer.WriteStartArray("outputs"u8);
        for (var i = 0; i < _outputPaths.Length; i++)
        {
            writer.WriteStringValue(_outputPaths[i]);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        CachingLoggingHelper.LogManifestSaved(log, path, count);
    }

    /// <summary>Gets rendered paths recorded independently of cache validity.</summary>
    /// <returns>Output-relative paths owned by the preceding build.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal FilePath[] GetOutputPaths() => _outputPaths;

    /// <summary>Records the rendered paths owned by a successful build.</summary>
    /// <param name="paths">Output-relative paths.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetOutputPaths(FilePath[] paths) => _outputPaths = paths;

    /// <summary>Writes the fields persisted for one rendered page.</summary>
    /// <param name="writer">Manifest writer positioned inside the entries array.</param>
    /// <param name="entry">Completed page.</param>
    private static void WriteEntry(Utf8JsonWriter writer, in ManifestEntry entry)
    {
        writer.WriteStartObject();
        writer.WriteString("path"u8, entry.RelativePath);
        writer.WriteBase64String("hash"u8, entry.ContentHash);
        writer.WriteNumber("len"u8, entry.OutputLengthBytes);
        writer.WriteEndObject();
    }

    /// <summary>Recovers output candidates from manifests that recorded only source paths.</summary>
    /// <param name="manifest">The preceding build's manifest.</param>
    /// <param name="outputRoot">Site output root.</param>
    /// <returns>The recorded or recovered output paths.</returns>
    private static FilePath[] ResolveLegacyOutputs(BuildManifest manifest, in DirectoryPath outputRoot)
    {
        if (manifest._outputPaths is [_, ..] || manifest._entries.Count is 0)
        {
            return manifest._outputPaths;
        }

        var paths = new FilePath[manifest._entries.Count * LegacyOutputShapeCount];
        var index = 0;
        foreach (var entry in manifest._entries.Values)
        {
            paths[index] = outputRoot.Relative(BuildPipelinePageProcessor.OutputPathFor(outputRoot, entry.RelativePath, false));
            index++;
            paths[index] = outputRoot.Relative(BuildPipelinePageProcessor.OutputPathFor(outputRoot, entry.RelativePath, true));
            index++;
        }

        return paths;
    }

    /// <summary>Reads the independent inventory of generated output files.</summary>
    /// <param name="root">Manifest document.</param>
    /// <param name="cancellationToken">Cancellation for reading output paths.</param>
    /// <returns>The recorded output-relative paths.</returns>
    private static FilePath[] ReadOutputPaths(in JsonElement root, CancellationToken cancellationToken)
    {
        if (!root.TryGetProperty("outputs"u8, out var outputs) || outputs.ValueKind is not JsonValueKind.Array)
        {
            return [];
        }

        var paths = new FilePath[outputs.GetArrayLength()];
        var index = 0;
        foreach (var output in outputs.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (output.ValueKind is not JsonValueKind.String)
            {
                continue;
            }

            FilePath path = output.GetString()!;
            if (path.IsEmpty)
            {
                continue;
            }

            paths[index] = path;
            index++;
        }

        if (index != paths.Length)
        {
            Array.Resize(ref paths, index);
        }

        return paths;
    }

    /// <summary>Validates the document shape and exposes the build fingerprint and entries array.</summary>
    /// <param name="root">Root JSON element.</param>
    /// <param name="buildFingerprint">Build fingerprint on success.</param>
    /// <param name="entries">Entries array on success.</param>
    /// <returns>True when the document matches the expected schema.</returns>
    private static bool TryReadDocument(in JsonElement root, out byte[] buildFingerprint, out JsonElement entries)
    {
        buildFingerprint = [];
        entries = default;
        if (!HasCurrentSchema(root))
        {
            return false;
        }

        if (!root.TryGetProperty("build"u8, out var buildProp) || buildProp.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        if (!buildProp.TryGetBytesFromBase64(out var fingerprint) || fingerprint.Length is 0)
        {
            return false;
        }

        if (!root.TryGetProperty("entries"u8, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        buildFingerprint = fingerprint;
        entries = array;
        return true;
    }

    /// <summary>Checks whether a document uses the current manifest schema.</summary>
    /// <param name="root">Manifest document.</param>
    /// <returns>True when the document declares the current schema.</returns>
    private static bool HasCurrentSchema(in JsonElement root) =>
        root.ValueKind is JsonValueKind.Object
        && root.TryGetProperty("schema"u8, out var schema)
        && schema.ValueKind is JsonValueKind.Number
        && schema.TryGetInt32(out var version)
        && version == SchemaVersion;

    /// <summary>Indexes the valid entries, keeping the last entry for each path.</summary>
    /// <param name="entries">Entries JSON array.</param>
    /// <param name="cancellationToken">Cancellation for reading entries.</param>
    /// <returns>Lookup by relative path.</returns>
    private static Dictionary<FilePath, ManifestEntry> ReadEntries(in JsonElement entries, CancellationToken cancellationToken)
    {
        Dictionary<FilePath, ManifestEntry>? indexed = null;
        foreach (var item in entries.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryReadEntry(item, out var entry))
            {
                continue;
            }

            indexed ??= [with(entries.GetArrayLength())];
            indexed[entry.RelativePath] = entry;
        }

        return indexed ?? EmptyCollections.DictionaryFor<FilePath, ManifestEntry>();
    }

    /// <summary>Reads one entry object.</summary>
    /// <param name="item">JSON object element.</param>
    /// <param name="entry">Parsed entry on success.</param>
    /// <returns>True when the object had every required property.</returns>
    private static bool TryReadEntry(in JsonElement item, out ManifestEntry entry)
    {
        entry = default;
        if (item.ValueKind is not JsonValueKind.Object
            || !item.TryGetProperty("path"u8, out var pathProp)
            || pathProp.ValueKind is not JsonValueKind.String
            || !item.TryGetProperty("hash"u8, out var hashProp)
            || hashProp.ValueKind is not JsonValueKind.String
            || !TryReadOutputLength(item, out var length))
        {
            return false;
        }

        FilePath path = pathProp.GetString()!;
        if (path.IsEmpty || !hashProp.TryGetBytesFromBase64(out var hash))
        {
            return false;
        }

        entry = new(path, hash, length);
        return true;
    }

    /// <summary>Reads a valid output length from an entry.</summary>
    /// <param name="item">Entry object.</param>
    /// <param name="length">Byte count on success.</param>
    /// <returns>True when the entry records a nonnegative integer length.</returns>
    private static bool TryReadOutputLength(in JsonElement item, out long length)
    {
        length = 0;
        return item.TryGetProperty("len"u8, out var property)
            && property.ValueKind is JsonValueKind.Number
            && property.TryGetInt64(out length)
            && length >= 0;
    }
}
