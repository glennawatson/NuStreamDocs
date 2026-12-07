// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using SourceDocParser;
using SourceDocParser.Zensical.Options;
using SourceDocParser.Zensical.Routing;

namespace NuStreamDocs.CSharpApiGenerator;

/// <summary>Configuration options for the C# reference generator.</summary>
/// <param name="Inputs">Assembly-acquisition strategies; concatenated in order.</param>
/// <param name="OutputMarkdownSubdirectory">Output subdirectory under the docs root for emit-mode Markdown.</param>
/// <param name="Mode">How metadata is handed to the build pipeline; defaults to <see cref="CSharpApiGeneratorMode.EmitMarkdown"/>.</param>
/// <param name="EmitIndexPage">When true, writes a top-level <c>index.md</c> landing page at the API output root listing every generated namespace. Defaults to <see langword="true"/>.</param>
/// <param name="IndexTitle">UTF-8 heading bytes for the generated landing page; falls back to <c>API Reference</c> when null or empty. Use a <c>"..."u8</c> literal at the call site.</param>
/// <param name="IndexIntroduction">Optional UTF-8 intro paragraph bytes rendered between the heading and the namespace list. Use a <c>"..."u8</c> literal at the call site.</param>
/// <param name="IndexOrder">
/// Optional <c>Order:</c> frontmatter integer for the generated landing page so the API entry
/// sits in a fixed slot in the parent nav (Statiq convention). <see langword="null"/> emits no
/// <c>Order:</c> block.
/// </param>
[System.Diagnostics.DebuggerDisplay("CSharpApiGeneratorOptions: {ToString(),nq}")]
public sealed record CSharpApiGeneratorOptions(
    CSharpApiGeneratorInput[] Inputs,
    PathSegment OutputMarkdownSubdirectory,
    CSharpApiGeneratorMode Mode,
    bool EmitIndexPage = true,
    byte[]? IndexTitle = null,
    byte[]? IndexIntroduction = null,
    int? IndexOrder = null)
{
    /// <summary>Gets the default subdirectory name for emit-mode reference pages.</summary>
    public static PathSegment DefaultOutputSubdirectory => new("api");

    /// <summary>Gets the default Microsoft Learn base URL used for unwalked BCL type links.</summary>
    public static UrlPath DefaultMicrosoftLearnBaseUrl => new(ZensicalEmitterOptions.DefaultMicrosoftLearnBaseUrl);

    /// <summary>Gets the page-splitting layout used to emit API reference pages. Defaults to <see cref="ZensicalPageLayout.MemberPages"/>.</summary>
    public ZensicalPageLayout Layout { get; init; } = ZensicalPageLayout.MemberPages;

    /// <summary>Gets the presentation style for members rendered inline on type, category, namespace, or package pages. Defaults to <see cref="ZensicalInlineMemberStyle.Expanded"/>.</summary>
    public ZensicalInlineMemberStyle InlineMemberStyle { get; init; } = ZensicalInlineMemberStyle.Expanded;

    /// <summary>
    /// Gets the minimum overload-group count on a type before <see cref="ZensicalPageLayout.MemberPages"/>
    /// or <see cref="ZensicalPageLayout.MemberKindPages"/> splits members onto subpages.
    /// </summary>
    public int MinimumMembersForSeparatePages { get; init; }

    /// <summary>
    /// Gets an optional upper bound on total emitted API pages; when exceeded, the planner steps
    /// to a coarser layout that fits within the budget.
    /// </summary>
    public int? MaxPages { get; init; }

    /// <summary>Gets a value indicating whether types and members marked <c>[Obsolete]</c> are excluded from output.</summary>
    public bool ExcludeObsolete { get; init; }

    /// <summary>Gets a value indicating whether Mermaid class-hierarchy diagrams are emitted on documented types. Defaults to <see langword="true"/>.</summary>
    public bool IncludeHierarchyDiagrams { get; init; } = true;

    /// <summary>Gets a value indicating whether emitted API pages participate in client-side search indexing. Defaults to <see langword="true"/>.</summary>
    public bool IncludeInSearch { get; init; } = true;

    /// <summary>Gets the base URL used to mint Microsoft Learn cross-links for unwalked BCL types.</summary>
    public UrlPath MicrosoftLearnBaseUrl { get; init; } = DefaultMicrosoftLearnBaseUrl;

    /// <summary>Gets the ordered assembly-prefix routing rules mapping assemblies to output package folders.</summary>
    public PackageRoutingRule[] PackageRouting { get; init; } = [];

    /// <summary>Builds an options record for one or more input shapes using <see cref="DefaultOutputSubdirectory"/> and <see cref="CSharpApiGeneratorMode.EmitMarkdown"/>.</summary>
    /// <param name="inputs">One or more input shapes.</param>
    /// <returns>An options record.</returns>
    public static CSharpApiGeneratorOptions From(params ReadOnlySpan<CSharpApiGeneratorInput> inputs) =>
        new([.. inputs], DefaultOutputSubdirectory, CSharpApiGeneratorMode.EmitMarkdown);

    /// <summary>Builds an options record for the manifest input shape.</summary>
    /// <param name="rootDirectory">Repository root containing <c>nuget-packages.json</c>.</param>
    /// <param name="apiCachePath">Destination root for fetched packages.</param>
    /// <returns>An options record using <see cref="DefaultOutputSubdirectory"/> and <see cref="CSharpApiGeneratorMode.EmitMarkdown"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CSharpApiGeneratorOptions
        FromManifest(in DirectoryPath rootDirectory, in DirectoryPath apiCachePath) =>
        From(new NuGetManifestInput(rootDirectory, apiCachePath));

    /// <summary>Builds an options record for the manifest input shape with a custom output subdirectory.</summary>
    /// <param name="rootDirectory">Repository root containing <c>nuget-packages.json</c>.</param>
    /// <param name="apiCachePath">Destination root for fetched packages.</param>
    /// <param name="outputMarkdownSubdirectory">Output subdirectory under the docs root.</param>
    /// <returns>An options record using <see cref="CSharpApiGeneratorMode.EmitMarkdown"/>.</returns>
    public static CSharpApiGeneratorOptions FromManifest(
        in DirectoryPath rootDirectory,
        in DirectoryPath apiCachePath,
        in PathSegment outputMarkdownSubdirectory) =>
        new(
            [new NuGetManifestInput(rootDirectory, apiCachePath)],
            outputMarkdownSubdirectory,
            CSharpApiGeneratorMode.EmitMarkdown);

    /// <summary>Builds an options record for the inline-NuGet-packages shape.</summary>
    /// <param name="packages">Packages to fetch.</param>
    /// <param name="apiCachePath">Destination root for fetched packages and the synthesized manifest.</param>
    /// <returns>An options record using <see cref="DefaultOutputSubdirectory"/> and <see cref="CSharpApiGeneratorMode.EmitMarkdown"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CSharpApiGeneratorOptions FromPackages(
        NuGetPackageReference[] packages,
        in DirectoryPath apiCachePath) =>
        From(new NuGetPackagesInput(packages, apiCachePath));

    /// <summary>Builds an options record for local pre-built assemblies.</summary>
    /// <param name="tfm">TFM the assemblies were built for.</param>
    /// <param name="assemblyPaths">Absolute paths to the <c>.dll</c> files to walk.</param>
    /// <returns>An options record using <see cref="DefaultOutputSubdirectory"/> and <see cref="CSharpApiGeneratorMode.EmitMarkdown"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CSharpApiGeneratorOptions FromAssemblies(in ApiCompatString tfm, FilePath[] assemblyPaths) =>
        From(new LocalAssembliesInput(tfm, assemblyPaths));

    /// <summary>Builds an options record around a caller-supplied <see cref="IAssemblySource"/>.</summary>
    /// <param name="source">The caller-built source.</param>
    /// <returns>An options record using <see cref="DefaultOutputSubdirectory"/> and <see cref="CSharpApiGeneratorMode.EmitMarkdown"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CSharpApiGeneratorOptions FromSource(IAssemblySource source) =>
        From(new CustomInput(source));

    /// <summary>Creates the <see cref="ZensicalEmitterOptions"/> corresponding to this configuration.</summary>
    /// <returns>A configured <see cref="ZensicalEmitterOptions"/> instance.</returns>
    public ZensicalEmitterOptions ToEmitterOptions() =>
        new(PackageRouting, MicrosoftLearnBaseUrl.Value, IncludeInSearch)
        {
            Layout = Layout,
            InlineMemberStyle = InlineMemberStyle,
            MinimumMembersForSeparatePages = MinimumMembersForSeparatePages,
            MaxPages = MaxPages,
            ExcludeObsolete = ExcludeObsolete,
            IncludeHierarchyDiagrams = IncludeHierarchyDiagrams,
        };

    /// <summary>Throws when the input shape or emitter settings are invalid.</summary>
    /// <exception cref="ArgumentException">When a required field is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentNullException">When <see cref="Inputs"/> or <see cref="PackageRouting"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When layout, inline style, member threshold, or page budget is out of range.</exception>
    public void Validate()
    {
        if (OutputMarkdownSubdirectory.IsEmpty)
        {
            throw new ArgumentException(
                "OutputMarkdownSubdirectory must be non-empty.",
                nameof(OutputMarkdownSubdirectory));
        }

        if (Inputs.Length is 0)
        {
            throw new ArgumentException("At least one input must be supplied.", nameof(Inputs));
        }

        for (var i = 0; i < Inputs.Length; i++)
        {
            ValidateInput(Inputs[i]);
        }

        ValidateEmitterSettings(this);
    }

    /// <summary>Validates emitter layout, budget, URL, and routing rules.</summary>
    /// <param name="options">Options to validate.</param>
    /// <exception cref="ArgumentException">When <see cref="MicrosoftLearnBaseUrl"/> or a routing rule field is empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException">When <see cref="PackageRouting"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When layout, inline style, member threshold, or page budget is out of range.</exception>
    private static void ValidateEmitterSettings(CSharpApiGeneratorOptions options)
    {
        if (options.Layout is < ZensicalPageLayout.MemberPages or > ZensicalPageLayout.PackagePages)
        {
            throw new ArgumentOutOfRangeException(nameof(Layout), options.Layout, "Unsupported page layout.");
        }

        if (options.InlineMemberStyle is < ZensicalInlineMemberStyle.Expanded or > ZensicalInlineMemberStyle.Collapsible)
        {
            throw new ArgumentOutOfRangeException(nameof(InlineMemberStyle), options.InlineMemberStyle, "Unsupported inline member style.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(options.MinimumMembersForSeparatePages, nameof(MinimumMembersForSeparatePages));
        if (options.MaxPages is { } maxPages)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxPages, 0, nameof(MaxPages));
        }

        if (options.MicrosoftLearnBaseUrl.IsEmpty)
        {
            throw new ArgumentException("MicrosoftLearnBaseUrl must be non-empty.", nameof(MicrosoftLearnBaseUrl));
        }

        ArgumentNullException.ThrowIfNull(options.PackageRouting, nameof(PackageRouting));
        for (var i = 0; i < options.PackageRouting.Length; i++)
        {
            var rule = options.PackageRouting[i];
            ArgumentException.ThrowIfNullOrWhiteSpace(rule.FolderName);
            ArgumentException.ThrowIfNullOrWhiteSpace(rule.AssemblyPrefix);
        }
    }

    /// <summary>Per-shape required-field validation.</summary>
    /// <param name="input">Input to validate.</param>
    /// <exception cref="ArgumentException">The input shape is unsupported or has a missing required value.</exception>
    private static void ValidateInput(CSharpApiGeneratorInput input)
    {
        switch (input)
        {
            case NuGetManifestInput m:
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(m.RootDirectory);
                    ArgumentException.ThrowIfNullOrWhiteSpace(m.ApiCachePath);
                    return;
                }

            case NuGetPackagesInput p:
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(p.ApiCachePath);
                    return;
                }

            case LocalAssembliesInput l:
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(l.Tfm);
                    return;
                }

            case CustomInput:
                {
                    return;
                }

            default:
                throw CSharpApiGeneratorInput.CreateUnknownInputException(input);
        }
    }
}
