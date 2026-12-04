// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Autorefs;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Xrefs;

/// <summary>DocFX-style xrefmap plugin: imports external xrefmaps into the shared <see cref="AutorefsRegistry"/> at configure time and emits <c>xrefmap.json</c> at finalize.</summary>
[System.Diagnostics.DebuggerDisplay("XrefsPlugin: {Registry}")]
public sealed class XrefsPlugin : IBuildConfigurePlugin, IBuildFinalizePlugin
{
    /// <summary>Shared <see cref="HttpClient"/> for import fetches.</summary>
    private static readonly HttpClient SharedClient = new();

    /// <summary>Configured options.</summary>
    private readonly XrefsOptions _options;

    /// <summary>Initializes a new instance of the <see cref="XrefsPlugin"/> class with default options and a fresh registry.</summary>
    public XrefsPlugin()
        : this(new(), XrefsOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="XrefsPlugin"/> class with default options.</summary>
    /// <param name="registry">Shared autorefs registry.</param>
    public XrefsPlugin(AutorefsRegistry registry)
        : this(registry, XrefsOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="XrefsPlugin"/> class.</summary>
    /// <param name="registry">Shared autorefs registry.</param>
    /// <param name="options">Plugin options.</param>
    public XrefsPlugin(AutorefsRegistry registry, XrefsOptions options)
    {
        options.Validate();
        Registry = registry;
        _options = options;
    }

    /// <summary>Gets the shared registry the plugin reads from and writes into.</summary>
    public AutorefsRegistry Registry { get; }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "xrefs"u8;

    /// <inheritdoc/>
    public PluginPriority ConfigurePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public PluginPriority FinalizePriority => PluginPriority.Normal;

    /// <inheritdoc/>
    public async ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
    {
        _ = context;
        if (_options.Imports.Length is 0)
        {
            return;
        }

        for (var i = 0; i < _options.Imports.Length; i++)
        {
            await ImportOneAsync(_options.Imports[i], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public ValueTask FinalizeAsync(BuildFinalizeContext context, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (!_options.EmitMap)
        {
            return ValueTask.CompletedTask;
        }

        _ = Directory.CreateDirectory(context.OutputRoot);
        var outputPath = Path.Combine(context.OutputRoot, _options.OutputFileName);
        XrefMapWriter.Write(outputPath, _options.BaseUrl, Registry.Snapshot());
        return ValueTask.CompletedTask;
    }

    /// <summary>Reads <paramref name="source"/> as a local file (when it exists) or fetches it as <c>http(s)://</c>.</summary>
    /// <param name="source">Local path or URL.</param>
    /// <param name="client">HTTP client for remote imports; null uses the shared client.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Document bytes; empty on miss or transport error.</returns>
    internal static async Task<byte[]> ReadImportBytesAsync(ApiCompatString source, HttpClient? client, CancellationToken cancellationToken)
    {
        if (File.Exists(source))
        {
            return await File.ReadAllBytesAsync(source, cancellationToken).ConfigureAwait(false);
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return [];
        }

        try
        {
            return await (client ?? SharedClient).GetByteArrayAsync(uri, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return [];
        }
        catch (TaskCanceledException)
        {
            return [];
        }
    }

    /// <summary>Resolves the effective URL prefix for an import, using the override before the embedded <c>baseUrl</c>.</summary>
    /// <param name="optionOverride">Caller-supplied base URL bytes.</param>
    /// <param name="embedded">Embedded <c>baseUrl</c> bytes from the imported file.</param>
    /// <returns>The effective prefix; empty when neither was set.</returns>
    private static byte[] ResolvePrefix(byte[] optionOverride, byte[] embedded) =>
        optionOverride.Length > 0 ? optionOverride : embedded;

    /// <summary>Joins a prefix and a relative href with one slash at the boundary.</summary>
    /// <param name="prefix">Base URL or path prefix bytes.</param>
    /// <param name="suffix">Nonempty relative href bytes.</param>
    /// <returns>Combined UTF-8 URL bytes.</returns>
    private static byte[] CombineBytes(ReadOnlySpan<byte> prefix, byte[] suffix) =>
        prefix.IsEmpty
            ? suffix
            : (prefix[^1], suffix[0]) switch
            {
                ((byte)'/', (byte)'/') => Utf8Concat.Concat(prefix, suffix.AsSpan(1)),
                ((byte)'/', _) or (_, (byte)'/') => Utf8Concat.Concat(prefix, suffix),
                _ => Utf8Concat.Concat(prefix, "/"u8, suffix),
            };

    /// <summary>Encodes the option-override base URL to UTF-8 bytes once per import; returns an empty array when the option is unset.</summary>
    /// <param name="baseUrl">Option-supplied base URL.</param>
    /// <returns>UTF-8 base-URL bytes.</returns>
    private static byte[] EncodeImportBaseUrl(string? baseUrl) =>
        string.IsNullOrEmpty(baseUrl) ? [] : Encoding.UTF8.GetBytes(baseUrl);

    /// <summary>Fetches one import (local file or remote URL) and registers every entry into <see cref="Registry"/>.</summary>
    /// <param name="import">Import to fetch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task tracking the fetch + register work.</returns>
    private async Task ImportOneAsync(XrefImport import, CancellationToken cancellationToken)
    {
        var bytes = await ReadImportBytesAsync(import.Source, null, cancellationToken).ConfigureAwait(false);
        if (bytes.Length is 0)
        {
            return;
        }

        var payload = XrefMapReader.Read(bytes);
        var prefixBytes = ResolvePrefix(EncodeImportBaseUrl(import.BaseUrl), payload.BaseUrl);
        AutorefsRegistry.PrepareForImport(Registry, payload.Entries.Length);
        for (var i = 0; i < payload.Entries.Length; i++)
        {
            var (uid, href) = payload.Entries[i];
            var combined = CombineBytes(prefixBytes, href);
            AutorefsRegistry.RegisterOwnedReference(Registry, uid, combined);
        }
    }
}
