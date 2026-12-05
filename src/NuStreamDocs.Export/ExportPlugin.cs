// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Text;
using System.Collections.Concurrent;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Export;

/// <summary>Harvests rendered documentation chapters across a build and emits a consolidated print/PDF-ready <c>/print.html</c> bundle.</summary>
[System.Diagnostics.DebuggerDisplay("ExportPlugin: {Name}")]
public sealed class ExportPlugin : IBuildConfigurePlugin, IPageScanPlugin, IBuildFinalizePlugin
{
    /// <summary>Maximum decimal digits in a positive chapter ordinal.</summary>
    private const int OrdinalDigits = 10;

    /// <summary>Maximum chapter hash count kept on the stack.</summary>
    private const int StackHashCount = 256;

    /// <summary>Thread-safe per-build chapter queue.</summary>
    private readonly ConcurrentQueue<ExportPageEntry> _chapters = [];

    /// <summary>Configured options.</summary>
    private readonly ExportOptions _options;

    /// <summary>Directory-URL mode flag captured during configure.</summary>
    private bool _useDirectoryUrls;

    /// <summary>Initializes a new instance of the <see cref="ExportPlugin"/> class with default options.</summary>
    public ExportPlugin()
        : this(ExportOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ExportPlugin"/> class.</summary>
    /// <param name="options">Export options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is <c>null</c>.</exception>
    public ExportPlugin(ExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "export"u8;

    /// <inheritdoc/>
    public PluginPriority ConfigurePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority ScanPriority => new(PluginBand.Late);

    /// <inheritdoc/>
    public PluginPriority FinalizePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        _useDirectoryUrls = context.UseDirectoryUrls;
        _chapters.Clear();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public void Scan(in PageScanContext context)
    {
        if (context.RelativePath.IsEmpty)
        {
            return;
        }

        var servedUrl = Utf8MarkdownUrl.FromRelativePath(context.RelativePath, _useDirectoryUrls);
        var entry = ExportHtmlExtractor.Extract(context.RelativePath.Value, servedUrl, context.Html);
        _chapters.Enqueue(entry);
    }

    /// <inheritdoc/>
    public async ValueTask FinalizeAsync(BuildFinalizeContext context, CancellationToken cancellationToken)
    {
        if (_chapters.IsEmpty || context.OutputRoot.IsEmpty)
        {
            return;
        }

        ExportPageEntry[] snapshot = [.. _chapters];
        DisambiguateSectionIds(snapshot);
        Array.Sort(snapshot, CompareEntries);

        using var rental = PageBuilderPool.Rent();
        var writer = rental.Writer;
        ExportDocumentWriter.WriteDocument(_options, snapshot, writer);
        var outPath = context.OutputRoot.File(_options.OutputFileName);
        _ = outPath.Directory.Create();
        await outPath.WriteAllBytesAsync(writer.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Orders <c>index.md</c> first, followed by ordinal path comparison.</summary>
    /// <param name="left">Left entry.</param>
    /// <param name="right">Right entry.</param>
    /// <returns>Signed comparison value.</returns>
    internal static int CompareEntries(ExportPageEntry left, ExportPageEntry right)
    {
        var leftIsRoot = string.Equals(left.SortKey, "index.md", StringComparison.OrdinalIgnoreCase);
        var rightIsRoot = string.Equals(right.SortKey, "index.md", StringComparison.OrdinalIgnoreCase);
        if (leftIsRoot != rightIsRoot)
        {
            return leftIsRoot ? -1 : 1;
        }

        return string.CompareOrdinal(left.SortKey, right.SortKey);
    }

    /// <summary>Disambiguates equal normalized IDs in source-path order before creating links.</summary>
    /// <param name="entries">Owned snapshot, subsequently sorted into reading order.</param>
    private static void DisambiguateSectionIds(ExportPageEntry[] entries)
    {
        if (!HasRepeatedSectionHash(entries))
        {
            return;
        }

        Array.Sort(entries, static (left, right) =>
        {
            var order = left.SectionId.AsSpan().SequenceCompareTo(right.SectionId);
            return order != 0 ? order : CompareEntries(left, right);
        });

        var first = 0;
        Span<byte> ordinal = stackalloc byte[OrdinalDigits];
        for (var i = 1; i < entries.Length; i++)
        {
            var id = entries[first].SectionId;
            if (!entries[i].SectionId.AsSpan().SequenceEqual(id))
            {
                first = i;
                continue;
            }

            // Normalization never produces consecutive dashes, so a numbered ID
            // cannot collide with another chapter's unnumbered ID.
            _ = Utf8Formatter.TryFormat(i - first + 1, ordinal, out var length);
            entries[i] = entries[i] with { SectionId = Utf8Concat.Concat(id, "--"u8, ordinal[..length]) };
        }
    }

    /// <summary>Rules out duplicate IDs without sorting the chapters when their hashes are distinct.</summary>
    /// <param name="entries">Captured chapters.</param>
    /// <returns>Whether any two IDs may be equal.</returns>
    private static bool HasRepeatedSectionHash(ReadOnlySpan<ExportPageEntry> entries)
    {
        int[]? rented = null;
        Span<int> hashes = entries.Length <= StackHashCount
            ? stackalloc int[entries.Length]
            : (rented = ArrayPool<int>.Shared.Rent(entries.Length)).AsSpan(0, entries.Length);
        try
        {
            for (var i = 0; i < entries.Length; i++)
            {
                hashes[i] = ByteArrayComparer.Instance.GetHashCode(entries[i].SectionId);
            }

            hashes.Sort();
            for (var i = 1; i < hashes.Length; i++)
            {
                if (hashes[i] == hashes[i - 1])
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<int>.Shared.Return(rented);
            }
        }
    }
}
