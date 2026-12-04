// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Sitemap;

/// <summary>
/// Emits meta-refresh HTML stubs at <c>from</c> paths that point at
/// <c>to</c> URLs. Mappings come from three sources: registration-time
/// <c>(from, to)</c> tuples, an optional <c>redirects.yml</c> file at
/// the input root, and per-page <c>aliases:</c> frontmatter lists.
/// Static entries win over per-page aliases on conflict.
/// </summary>
[System.Diagnostics.DebuggerDisplay("RedirectsPlugin: {Name}")]
public sealed class RedirectsPlugin : IBuildDiscoverPlugin, IBuildFinalizePlugin
{
    /// <summary>Initial alias capacity.</summary>
    private const int InitialAliasCapacity = 4;

    /// <summary>Initial redirect page capacity.</summary>
    private const int InitialRedirectPageCapacity = 512;

    /// <summary>ASCII-only case offset between uppercase and lowercase letters.</summary>
    private const byte AsciiCaseOffset = 32;

    /// <summary>HTML extension bytes used to swap a markdown extension on the rendered page URL.</summary>
    private static readonly byte[] HtmlExtension = [.. ".html"u8];

    /// <summary>Trailing <c>index.html</c> appendix for directory-style aliases (<c>foo/</c>).</summary>
    private static readonly byte[] IndexHtml = [.. "index.html"u8];

    /// <summary>Static <c>(from, to)</c> entries supplied at construction.</summary>
    private readonly Dictionary<byte[], byte[]> _seed;

    /// <summary>Aliases harvested from page frontmatter.</summary>
    private readonly Dictionary<byte[], byte[]> _aliases = [with(ByteArrayComparer.Instance)];

    /// <summary>Plugin options.</summary>
    private readonly RedirectsOptions _options;

    /// <summary>UTF-8 form of <see cref="RedirectsOptions.AliasFrontmatterKey"/>.</summary>
    private readonly byte[] _aliasKeyBytes;

    /// <summary>Initializes a new instance of the <see cref="RedirectsPlugin"/> class with default options and no static entries.</summary>
    public RedirectsPlugin()
        : this(RedirectsOptions.Default, [])
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RedirectsPlugin"/> class with the given <paramref name="entries"/> and default options.</summary>
    /// <param name="entries">Tuples of <c>(fromPath, toUrl)</c>.</param>
    public RedirectsPlugin(params (UrlPath From, UrlPath To)[] entries)
        : this(RedirectsOptions.Default, entries)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RedirectsPlugin"/> class with explicit options and static entries.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="entries">Static tuples of <c>(fromPath, toUrl)</c> merged with config-file and alias entries at finalize.</param>
    public RedirectsPlugin(in RedirectsOptions options, (UrlPath From, UrlPath To)[] entries)
    {
        _options = options;
        _aliasKeyBytes = Utf8Encoder.Encode(options.AliasFrontmatterKey);
        _seed = [with(entries.Length, ByteArrayComparer.Instance)];
        for (var i = 0; i < entries.Length; i++)
        {
            var (from, to) = entries[i];
            if (!string.IsNullOrWhiteSpace(from.Value) && !string.IsNullOrWhiteSpace(to.Value))
            {
                _seed[Utf8Encoder.Encode(from)] = Utf8Encoder.Encode(to);
            }
        }
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "redirects"u8;

    /// <inheritdoc/>
    public PluginPriority DiscoverPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority FinalizePriority => new(PluginBand.Late);

    /// <summary>Gets markdown extension bytes recognized when computing the rendered URL.</summary>
    private static ReadOnlySpan<byte> MarkdownExtension => ".md"u8;

    /// <inheritdoc/>
    public async ValueTask DiscoverAsync(BuildDiscoverContext context, CancellationToken cancellationToken)
    {
        var inputRoot = context.InputRoot;
        if (inputRoot.IsEmpty || !Directory.Exists(inputRoot))
        {
            return;
        }

        if (_options.ScanFrontmatterAliases && _aliasKeyBytes.Length > 0)
        {
            await ScanFrontmatterAliasesAsync(inputRoot, cancellationToken).ConfigureAwait(false);
        }

        if (!_options.LoadConfigFile || string.IsNullOrEmpty(_options.ConfigFileName))
        {
            return;
        }

        var configPath = Path.Combine(inputRoot.Value, _options.ConfigFileName);
        if (!File.Exists(configPath))
        {
            return;
        }

        var bytes = await File.ReadAllBytesAsync(configPath, cancellationToken).ConfigureAwait(false);
        LoadFlatYaml(bytes, _seed);
    }

    /// <inheritdoc/>
    public async ValueTask FinalizeAsync(BuildFinalizeContext context, CancellationToken cancellationToken)
    {
        Dictionary<byte[], byte[]> merged = [with(_seed.Count + _aliases.Count, ByteArrayComparer.Instance)];
        foreach (var entry in _seed)
        {
            merged[entry.Key] = entry.Value;
        }

        foreach (var entry in _aliases)
        {
            // Static entries win over per-page aliases on conflict.
            _ = merged.TryAdd(entry.Key, entry.Value);
        }

        if (merged.Count is 0)
        {
            return;
        }

        foreach (var entry in merged)
        {
            await WriteStubAsync(context.OutputRoot, entry.Key, entry.Value, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Converts a source path relative to the docs directory to a flat HTML URL.</summary>
    /// <param name="markdownPath">Source path relative to the docs directory.</param>
    /// <returns>UTF-8 URL bytes with forward slashes; empty when the path is empty.</returns>
    internal static byte[] ToHtmlUrlBytes(FilePath markdownPath)
    {
        if (markdownPath.IsEmpty)
        {
            return [];
        }

        var pathSpan = markdownPath.AsSpan();
        var byteCount = Encoding.UTF8.GetByteCount(pathSpan);
        var stripMd = pathSpan.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        var output = new byte[stripMd ? byteCount - MarkdownExtension.Length + HtmlExtension.Length : byteCount];
        var written = stripMd
            ? Encoding.UTF8.GetBytes(pathSpan[..^MarkdownExtension.Length], output)
            : Encoding.UTF8.GetBytes(pathSpan, output);
        if (stripMd)
        {
            HtmlExtension.CopyTo(output.AsSpan(written));
        }

        for (var i = 0; i < output.Length; i++)
        {
            if (output[i] is (byte)'\\')
            {
                output[i] = (byte)'/';
            }
        }

        return output;
    }

    /// <summary>Reads a flat <c>key: value</c> top-level YAML mapping into <paramref name="sink"/>.</summary>
    /// <param name="bytes">UTF-8 YAML bytes.</param>
    /// <param name="sink">Destination dictionary; existing keys are overwritten when re-declared in the file.</param>
    private static void LoadFlatYaml(ReadOnlySpan<byte> bytes, Dictionary<byte[], byte[]> sink)
    {
        bytes = Utf8Bom.Strip(bytes);
        var cursor = 0;
        while (cursor < bytes.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(bytes, cursor);
            var line = bytes[cursor..lineEnd];
            cursor = lineEnd;
            if (!YamlByteScanner.IsTopLevelKey(line))
            {
                continue;
            }

            var key = YamlByteScanner.KeyOf(line);
            var colon = line.IndexOf((byte)':');
            var rawValue = YamlByteScanner.TrimWhitespace(line[(colon + 1)..]);
            var value = YamlByteScanner.Unquote(rawValue);
            if (value.IsEmpty)
            {
                continue;
            }

            sink[key.ToArray()] = value.ToArray();
        }
    }

    /// <summary>Pulls the inline-list or block-list values of <paramref name="keyBytes"/> from the frontmatter of <paramref name="source"/>.</summary>
    /// <param name="source">UTF-8 markdown bytes (frontmatter + body).</param>
    /// <param name="keyBytes">UTF-8 form of the top-level frontmatter key.</param>
    /// <returns>Each list entry as raw UTF-8 bytes; empty when the key is absent or has no list value.</returns>
    private static byte[][] ExtractAliases(ReadOnlySpan<byte> source, ReadOnlySpan<byte> keyBytes)
    {
        source = Utf8Bom.Strip(source);
        if (!source.StartsWith(YamlByteScanner.FrontmatterDelimiter))
        {
            return [];
        }

        var cursor = Utf8LineSpan.LfLineEnd(source, 0);
        while (cursor < source.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(source, cursor);
            var line = source[cursor..lineEnd];
            if (IsFrontmatterDelimiterLine(line))
            {
                return [];
            }

            if (!YamlByteScanner.IsTopLevelKey(line)
                || !YamlByteScanner.KeyOf(line).SequenceEqual(keyBytes))
            {
                cursor = lineEnd;
                continue;
            }

            var colon = line.IndexOf((byte)':');
            var inline = YamlByteScanner.TrimWhitespace(line[(colon + 1)..]);
            return inline is [(byte)'[', .., (byte)']']
                ? ParseInlineList(inline[1..^1])
                : ParseBlockList(source, lineEnd);
        }

        return [];
    }

    /// <summary>Parses an inline YAML list (<c>[a, b, c]</c>) into raw UTF-8 byte arrays.</summary>
    /// <param name="span">Inner bytes (without the surrounding brackets).</param>
    /// <returns>One byte-array per comma-separated entry.</returns>
    private static byte[][] ParseInlineList(ReadOnlySpan<byte> span)
    {
        List<byte[]> result = [with(InitialAliasCapacity)];
        var start = 0;
        for (var i = 0; i <= span.Length; i++)
        {
            if (i != span.Length && span[i] != (byte)',')
            {
                continue;
            }

            var slice = YamlByteScanner.TrimWhitespace(span[start..i]);
            slice = YamlByteScanner.Unquote(slice);
            if (!slice.IsEmpty)
            {
                result.Add(slice.ToArray());
            }

            start = i + 1;
        }

        return [.. result];
    }

    /// <summary>Parses indented <c>- value</c> rows starting at <paramref name="cursor"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="cursor">Offset of the first line below the key line.</param>
    /// <returns>One byte-array per list entry.</returns>
    private static byte[][] ParseBlockList(ReadOnlySpan<byte> source, int cursor)
    {
        List<byte[]> result = [with(InitialAliasCapacity)];
        while (cursor < source.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(source, cursor);
            var line = source[cursor..lineEnd];
            if (line[0] is not ((byte)' ' or (byte)'\t' or (byte)'-') || IsFrontmatterDelimiterLine(line))
            {
                break;
            }

            var trimmed = YamlByteScanner.TrimLeading(line);
            if (trimmed is not [(byte)'-', ..])
            {
                cursor = lineEnd;
                continue;
            }

            var entry = YamlByteScanner.TrimWhitespace(trimmed[1..]);
            entry = YamlByteScanner.Unquote(entry);
            if (!entry.IsEmpty)
            {
                result.Add(entry.ToArray());
            }

            cursor = lineEnd;
        }

        return [.. result];
    }

    /// <summary>Returns whether a complete source line is the frontmatter delimiter.</summary>
    /// <param name="line">One source line, including any line terminator.</param>
    /// <returns>True for a frontmatter boundary.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsFrontmatterDelimiterLine(ReadOnlySpan<byte> line) =>
        line.TrimEnd((byte)'\n').TrimEnd((byte)'\r').SequenceEqual(YamlByteScanner.FrontmatterDelimiter);

    /// <summary>Normalizes an alias entry to a forward-slashed UTF-8 path with an <c>.html</c> extension.</summary>
    /// <param name="alias">Raw alias bytes.</param>
    /// <returns>Normalized alias bytes; empty when input is whitespace-only.</returns>
    private static byte[] NormalizeAlias(ReadOnlySpan<byte> alias)
    {
        var trimmed = AsciiByteHelpers.TrimAsciiWhitespace(alias);
        if (trimmed.IsEmpty)
        {
            return [];
        }

        var suffix = ChooseSuffix(trimmed);
        var output = new byte[trimmed.Length + suffix.Length];
        for (var i = 0; i < trimmed.Length; i++)
        {
            var b = trimmed[i];
            output[i] = b is (byte)'\\' ? (byte)'/' : b;
        }

        suffix.CopyTo(output.AsSpan(trimmed.Length));
        return output;
    }

    /// <summary>Picks the suffix to append to a normalized alias body — <c>index.html</c> for directory-style, <c>.html</c> when an extension is missing, empty otherwise.</summary>
    /// <param name="trimmed">Whitespace-trimmed alias bytes; must be non-empty.</param>
    /// <returns>The suffix to append.</returns>
    private static ReadOnlySpan<byte> ChooseSuffix(ReadOnlySpan<byte> trimmed)
    {
        if (trimmed[^1] is (byte)'/' or (byte)'\\')
        {
            return IndexHtml;
        }

        return EndsWithHtml(trimmed) ? null : HtmlExtension;
    }

    /// <summary>Returns true when <paramref name="value"/> ends with <c>.html</c> (case-insensitive ASCII).</summary>
    /// <param name="value">Source bytes.</param>
    /// <returns>True for <c>.html</c> / <c>.HTML</c> / mixed-case variants.</returns>
    private static bool EndsWithHtml(ReadOnlySpan<byte> value)
    {
        if (value.Length < HtmlExtension.Length)
        {
            return false;
        }

        var tail = value[^HtmlExtension.Length..];
        for (var i = 0; i < HtmlExtension.Length; i++)
        {
            var a = tail[i];
            var b = HtmlExtension[i];
            if (a is >= (byte)'A' and <= (byte)'Z')
            {
                a += AsciiCaseOffset;
            }

            if (a != b)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Writes a single redirect stub to <paramref name="outputRoot"/>/<paramref name="fromPathBytes"/>.</summary>
    /// <param name="outputRoot">Absolute path to the site output directory.</param>
    /// <param name="fromPathBytes">Relative path of the redirect stub as UTF-8 bytes.</param>
    /// <param name="toUrlBytes">Destination URL as UTF-8 bytes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the stub has been written.</returns>
    private static async Task WriteStubAsync(
        DirectoryPath outputRoot,
        byte[] fromPathBytes,
        byte[] toUrlBytes,
        CancellationToken cancellationToken)
    {
        var fromPath = Encoding.UTF8.GetString(fromPathBytes);
        var absolute = Path.GetFullPath(Path.Combine(outputRoot.Value, fromPath));
        _ = Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        ArrayBufferWriter<byte> sink = new(InitialRedirectPageCapacity);
        BuildStub(toUrlBytes, sink);
        await File.WriteAllBytesAsync(absolute, sink.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Composes the meta-refresh HTML targeting <paramref name="urlBytes"/>.</summary>
    /// <param name="urlBytes">Destination URL as UTF-8 bytes.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <remarks>
    /// Site-relative targets are prefixed with <c>/</c> so the meta-refresh
    /// resolves the same regardless of where the stub lives in the tree.
    /// </remarks>
    private static void BuildStub(ReadOnlySpan<byte> urlBytes, ArrayBufferWriter<byte> sink)
    {
        var normalized = NormalizeRedirectTarget(urlBytes);
        sink.Write(
            "<!doctype html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n<title>Redirecting…</title>\n<meta http-equiv=\"refresh\" content=\"0; url="u8);
        XmlEntityEscaper.WriteEscaped(sink, normalized, XmlEntityEscaper.Mode.HtmlAttribute);
        sink.Write("\">\n<link rel=\"canonical\" href=\""u8);
        XmlEntityEscaper.WriteEscaped(sink, normalized, XmlEntityEscaper.Mode.HtmlAttribute);
        sink.Write("\">\n<meta name=\"robots\" content=\"noindex\">\n</head>\n<body>\n<p>Redirecting to <a href=\""u8);
        XmlEntityEscaper.WriteEscaped(sink, normalized, XmlEntityEscaper.Mode.HtmlAttribute);
        sink.Write("\">"u8);
        XmlEntityEscaper.WriteEscaped(sink, normalized, XmlEntityEscaper.Mode.HtmlAttribute);
        sink.Write("</a>…</p>\n</body>\n</html>\n"u8);
    }

    /// <summary>Returns <paramref name="urlBytes"/> unchanged when already absolute or root-relative; otherwise prepended with <c>/</c>.</summary>
    /// <param name="urlBytes">UTF-8 redirect-target bytes.</param>
    /// <returns>UTF-8 bytes the stub should embed.</returns>
    private static ReadOnlySpan<byte> NormalizeRedirectTarget(ReadOnlySpan<byte> urlBytes)
    {
        if (urlBytes.IsEmpty || urlBytes[0] is (byte)'/'
                             || urlBytes.StartsWith("http://"u8) || urlBytes.StartsWith("https://"u8))
        {
            return urlBytes;
        }

        var buffer = new byte[urlBytes.Length + 1];
        buffer[0] = (byte)'/';
        urlBytes.CopyTo(buffer.AsSpan(1));
        return buffer;
    }

    /// <summary>Walks every <c>*.md</c> file under <paramref name="inputRoot"/> and harvests <c>aliases:</c>-style entries from each frontmatter into <see cref="_aliases"/>.</summary>
    /// <param name="inputRoot">Absolute docs root.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the walk has finished.</returns>
    private async ValueTask ScanFrontmatterAliasesAsync(DirectoryPath inputRoot, CancellationToken cancellationToken)
    {
        var files = Directory.GetFiles(inputRoot, "*.md", SearchOption.AllDirectories);
        for (var i = 0; i < files.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = files[i];
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            var aliases = ExtractAliases(bytes, _aliasKeyBytes);
            if (aliases.Length is 0)
            {
                continue;
            }

            var pageUrl = ToHtmlUrlBytes(Path.GetRelativePath(inputRoot.Value, path));
            for (var a = 0; a < aliases.Length; a++)
            {
                var alias = NormalizeAlias(aliases[a]);
                if (alias.Length > 0)
                {
                    _aliases[alias] = pageUrl;
                }
            }
        }
    }
}
