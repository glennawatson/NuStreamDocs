// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.CSharpApiGenerator.Logging;
using NuStreamDocs.Common;
using NuStreamDocs.Logging;
using SourceDocParser;
using SourceDocParser.Model;
using SourceDocParser.Zensical;

namespace NuStreamDocs.CSharpApiGenerator;

/// <summary>Entry points that drive SourceDocParser against a configured <see cref="CSharpApiGeneratorOptions"/>.</summary>
public static class CSharpApiGenerator
{
    /// <summary>Runs the emit-mode pipeline and streams every rendered page through <paramref name="sink"/>.</summary>
    /// <param name="options">Generator options.</param>
    /// <param name="sink">Destination sink each page is written through; the caller chooses on-disk vs in-memory routing.</param>
    /// <param name="logger">Optional logger; <see cref="NullLogger.Instance"/> by default.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The extraction summary (canonical type count + emitted page count).</returns>
    public static async Task<ExtractionResult> GenerateAsync(
        CSharpApiGeneratorOptions options,
        IPageSink sink,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        options.Validate();

        var resolvedLogger = logger ?? NullLogger.Instance;
        var source = AssemblySourceFactory.Create(options.Inputs, resolvedLogger);
        using var sourceLifetime = source as IDisposable;

        return await PhaseTimer.RunAsync(
            resolvedLogger,
            l => LogGeneratorStartIfEnabled(l, options),
            static (l, result, secs) =>
                CSharpApiGeneratorLoggingHelper.LogGeneratorComplete(
                    l,
                    result.CanonicalTypes,
                    result.PagesEmitted,
                    secs),
            async () =>
            {
                ZensicalDocumentationEmitter emitter = new(options.ToEmitterOptions());
                MetadataExtractor extractor = new();
                return await extractor.RunAsync(source, sink, emitter, resolvedLogger, cancellationToken)
                    .ConfigureAwait(false);
            }).ConfigureAwait(false);
    }

    /// <summary>Reads and groups API metadata according to <paramref name="options"/> without emitting Markdown files.</summary>
    /// <param name="options">Generator options supplying inputs, package routing, and obsoletion filtering.</param>
    /// <param name="logger">Optional logger; <see cref="NullLogger.Instance"/> by default.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The grouped API metadata and assembly load-failure count.</returns>
    public static async Task<(GroupedApiMetadata Metadata, int LoadFailures)> ExtractGroupedAsync(
        CSharpApiGeneratorOptions options,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        options.Validate();

        var resolvedLogger = logger ?? NullLogger.Instance;
        var source = AssemblySourceFactory.Create(options.Inputs, resolvedLogger);
        using var sourceLifetime = source as IDisposable;

        return await PhaseTimer.RunAsync(
            resolvedLogger,
            l => LogDirectExtractStartIfEnabled(l, options),
            static (l, result, secs) =>
                CSharpApiGeneratorLoggingHelper.LogDirectExtractComplete(
                    l,
                    result.Metadata.IncludedTypes.Length,
                    0,
                    secs),
            async () =>
            {
                ZensicalDocumentationEmitter emitter = new(options.ToEmitterOptions());
                MetadataExtractor extractor = new();
                return await extractor.ExtractGroupedAsync(source, emitter.GroupingOptions, resolvedLogger, cancellationToken)
                    .ConfigureAwait(false);
            }).ConfigureAwait(false);
    }

    /// <summary>Runs the direct-mode pipeline and returns the merged catalog without touching disk.</summary>
    /// <param name="options">Generator options; <see cref="CSharpApiGeneratorOptions.OutputMarkdownSubdirectory"/> is ignored in direct mode.</param>
    /// <param name="logger">Optional logger; <see cref="NullLogger.Instance"/> by default.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The merged <see cref="DirectExtractionResult"/>.</returns>
    public static async Task<DirectExtractionResult> ExtractAsync(
        CSharpApiGeneratorOptions options,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        options.Validate();

        var resolvedLogger = logger ?? NullLogger.Instance;
        var source = AssemblySourceFactory.Create(options.Inputs, resolvedLogger);
        using var sourceLifetime = source as IDisposable;

        return await PhaseTimer.RunAsync(
            resolvedLogger,
            l => LogDirectExtractStartIfEnabled(l, options),
            static (l, result, secs) =>
                CSharpApiGeneratorLoggingHelper.LogDirectExtractComplete(
                    l,
                    result.CanonicalTypes.Length,
                    result.SourceLinks.Length,
                    secs),
            async () =>
            {
                MetadataExtractor extractor = new();
                return await extractor.ExtractAsync(source, resolvedLogger, cancellationToken).ConfigureAwait(false);
            }).ConfigureAwait(false);
    }

    /// <summary>Renders <paramref name="inputs"/> as a short human-readable label for log lines.</summary>
    /// <param name="inputs">Input shapes.</param>
    /// <returns>Label.</returns>
    internal static string DescribeInputs(CSharpApiGeneratorInput[] inputs)
    {
        if (inputs.Length is 1)
        {
            return DescribeInput(inputs[0]);
        }

        var parts = new string[inputs.Length];
        for (var i = 0; i < inputs.Length; i++)
        {
            parts[i] = DescribeInput(inputs[i]);
        }

        return string.Join(',', parts);
    }

    /// <summary>Renders one input as a short human-readable label via <see cref="StringCompose"/> — every branch is a single explicit allocation.</summary>
    /// <param name="input">Input shape.</param>
    /// <returns>Label.</returns>
    internal static string DescribeInput(CSharpApiGeneratorInput input) => input switch
    {
        NuGetManifestInput m => StringCompose.Concat("manifest:", m.RootDirectory.Value),
        NuGetPackagesInput p => StringCompose.ConcatInt("packages:", p.Packages.Length),
        LocalAssembliesInput l => StringCompose.ConcatInt(
            "assemblies:",
            l.AssemblyPaths.Length,
            StringCompose.Concat("@", l.Tfm.Value ?? string.Empty)),
        CustomInput => "custom-source",
        _ => input.GetType().Name
    };

    /// <summary>Emits the generator-start log only when the configured level is enabled.</summary>
    /// <param name="logger">Target logger.</param>
    /// <param name="options">Generator options.</param>
    private static void LogGeneratorStartIfEnabled(ILogger logger, CSharpApiGeneratorOptions options)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        CSharpApiGeneratorLoggingHelper.LogGeneratorStart(logger, DescribeInputs(options.Inputs));
    }

    /// <summary>Emits the direct-extract-start log only when the configured level is enabled.</summary>
    /// <param name="logger">Target logger.</param>
    /// <param name="options">Generator options.</param>
    private static void LogDirectExtractStartIfEnabled(ILogger logger, CSharpApiGeneratorOptions options)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        CSharpApiGeneratorLoggingHelper.LogDirectExtractStart(logger, DescribeInputs(options.Inputs));
    }
}
