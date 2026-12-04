// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Links;
using NuStreamDocs.Plugins;
using NuStreamDocs.Redirects.Logging;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Redirects;

/// <summary>Emits the <c>_redirects</c> file, per-redirect meta-refresh HTML pages, and the <c>_headers</c> file at the end of the build.</summary>
[System.Diagnostics.DebuggerDisplay("RedirectsPlugin: {Name}")]
public sealed class RedirectsPlugin : IBuildConfigurePlugin, IPageScanPlugin, IBuildFinalizePlugin
{
    /// <summary>Initial writer capacity for a short list of frontmatter aliases.</summary>
    private const int FrontmatterCapacity = 256;

    /// <summary>Byte separators that delimit entries inside a <c>redirect_from</c> frontmatter value (whitespace, commas, flow-list brackets, quotes).</summary>
    private static readonly byte[] FrontmatterSeparators =
        [(byte)' ', (byte)'\t', (byte)'\r', (byte)'\n', (byte)',', (byte)'[', (byte)']', (byte)'"', (byte)'\''];

    /// <summary>Plugin options.</summary>
    private readonly RedirectsOptions _options;

    /// <summary>Logger for diagnostics.</summary>
    private readonly ILogger _logger;

    /// <summary>Frontmatter key to read during each page scan.</summary>
    private readonly byte[][] _frontmatterKeys;

    /// <summary>Redirects collected from page frontmatter during the scan phase.</summary>
    private readonly ConcurrentBag<RedirectRule> _scanned = [];

    /// <summary>Whether the site emits directory-style URLs (captured during configure).</summary>
    private bool _useDirectoryUrls;

    /// <summary>Initializes a new instance of the <see cref="RedirectsPlugin"/> class with default options.</summary>
    public RedirectsPlugin()
        : this(RedirectsOptions.Default, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RedirectsPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public RedirectsPlugin(in RedirectsOptions options)
        : this(options, NullLogger.Instance)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RedirectsPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    /// <param name="logger">Logger for diagnostics.</param>
    public RedirectsPlugin(in RedirectsOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
        _frontmatterKeys = [options.FrontmatterKey];
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "redirects"u8;

    /// <inheritdoc/>
    public PluginPriority ConfigurePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority ScanPriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority FinalizePriority => PluginPriority.Normal;

    /// <summary>Gets the html extension.</summary>
    private static ApiCompatString HtmlExtension => ".html";

    /// <inheritdoc/>
    public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
    {
        _scanned.Clear();
        _useDirectoryUrls = context.UseDirectoryUrls;
        _ = cancellationToken;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public void Scan(in PageScanContext context)
    {
        if (!_options.ReadFrontmatterRedirects)
        {
            return;
        }

        using var values = PageBuilderPool.Rent(FrontmatterCapacity);
        FrontmatterValueExtractor.AppendKeysTo(context.Source, _frontmatterKeys, values.Writer);
        var raw = values.Writer.WrittenSpan;
        if (raw.IsEmpty)
        {
            return;
        }

        var pagePath = _useDirectoryUrls ? context.RelativePath : context.RelativePath.WithExtension(HtmlExtension);
        var target = ServedUrlBytes.FromPath(pagePath, _useDirectoryUrls, true);
        var start = 0;
        for (var i = 0; i <= raw.Length; i++)
        {
            var atSeparator = i == raw.Length || Array.IndexOf(FrontmatterSeparators, raw[i]) >= 0;
            if (!atSeparator)
            {
                continue;
            }

            if (i > start)
            {
                _scanned.Add(new(raw[start..i].ToArray(), target, true));
            }

            start = i + 1;
        }
    }

    /// <inheritdoc/>
    public async ValueTask FinalizeAsync(BuildFinalizeContext context, CancellationToken cancellationToken)
    {
        if (context.OutputRoot.IsEmpty)
        {
            return;
        }

        var redirects = MergeRedirects();
        var headerRules = BuildHeaderRules();

        if (_options.EmitRedirectsFile && redirects.Count > 0)
        {
            using var rental = PageBuilderPool.Rent();
            RedirectFileWriter.WriteRedirectsFile(redirects, rental.Writer);
            await context.OutputRoot.File("_redirects").WriteAllBytesAsync(rental.Writer.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
        }

        if (_options.EmitMetaRefreshPages && redirects.Count > 0)
        {
            await WriteMetaRefreshPagesAsync(context.OutputRoot, redirects, cancellationToken).ConfigureAwait(false);
        }

        if (_options.EmitHeadersFile && headerRules.Count > 0)
        {
            using var rental = PageBuilderPool.Rent();
            HeadersFileWriter.WriteHeadersFile(headerRules, rental.Writer);
            await context.OutputRoot.File("_headers").WriteAllBytesAsync(rental.Writer.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
        }

        RedirectsLogging.LogWritten(_logger, redirects.Count, headerRules.Count);
    }

    /// <summary>Merges the configured redirects with the ones scanned from frontmatter; configured entries win on a duplicate source.</summary>
    /// <returns>The merged redirect list.</returns>
    private List<RedirectRule> MergeRedirects()
    {
        List<RedirectRule> merged = [with(_options.Redirects.Length + _scanned.Count)];
        HashSet<byte[]> seen = [with(ByteArrayComparer.Instance)];
        for (var i = 0; i < _options.Redirects.Length; i++)
        {
            var rule = _options.Redirects[i];
            if (seen.Add(rule.From))
            {
                merged.Add(rule);
            }
        }

        foreach (var rule in _scanned)
        {
            if (seen.Add(rule.From))
            {
                merged.Add(rule);
            }
        }

        return merged;
    }

    /// <summary>Builds the <c>_headers</c> rule list: the default cache rules (when enabled) followed by the author's rules.</summary>
    /// <returns>The combined rule list.</returns>
    private List<HeaderRule> BuildHeaderRules()
    {
        List<HeaderRule> rules = [];
        if (_options.DefaultCacheHeaders)
        {
            rules.AddRange(HeadersFileWriter.DefaultRules());
        }

        rules.AddRange(_options.Headers);
        return rules;
    }

    /// <summary>Writes a meta-refresh HTML page for each redirect whose source path isn't already a rendered page.</summary>
    /// <param name="outputRoot">Site output directory.</param>
    /// <param name="redirects">The merged redirects.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when all pages have been written.</returns>
    private async Task WriteMetaRefreshPagesAsync(
        DirectoryPath outputRoot,
        List<RedirectRule> redirects,
        CancellationToken cancellationToken)
    {
        using var rental = PageBuilderPool.Rent();
        var writer = rental.Writer;
        for (var i = 0; i < redirects.Count; i++)
        {
            var rule = redirects[i];
            if (rule.From is not [_, ..] || rule.To is not [_, ..])
            {
                RedirectsLogging.LogIgnoredRedirect(
                    _logger,
                    rule.From is [_, ..] ? Encoding.UTF8.GetString(rule.From) : "<empty>");
                continue;
            }

            UrlPath fromPath = Encoding.UTF8.GetString(rule.From);
            var relativeFile = SourceToRelativeFile(fromPath);
            var targetFile = outputRoot.File(relativeFile);
            if (targetFile.Exists())
            {
                RedirectsLogging.LogSkippedClobber(_logger, fromPath);
                continue;
            }

            _ = targetFile.Directory.Create();
            RedirectFileWriter.WriteMetaRefreshHtml(rule.To, writer);
            await targetFile.WriteAllBytesAsync(writer.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
            writer.ResetWrittenCount();
        }
    }

    /// <summary>Maps a redirect-source URL path to the output file that holds its meta-refresh page.</summary>
    /// <param name="fromPath">The redirect source (a root-relative URL path).</param>
    /// <returns>A relative file path, using forward slashes.</returns>
    private FilePath SourceToRelativeFile(UrlPath fromPath)
    {
        FilePath rel = fromPath.Value.StartsWith('/') ? fromPath.Value[1..] : fromPath.Value;
        if (rel.IsEmpty)
        {
            return "index.html";
        }

        if (rel.EndsWith((string)HtmlExtension, StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
        {
            return rel;
        }

        if (rel.AsSpan().EndsWith('/'))
        {
            return StringCompose.Concat(rel.Value, "index.html");
        }

        return StringCompose.Concat(rel.Value, _useDirectoryUrls ? "/index.html" : (string)HtmlExtension);
    }
}
