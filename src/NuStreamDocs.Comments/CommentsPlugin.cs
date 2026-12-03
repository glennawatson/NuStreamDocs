// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Comments;

/// <summary>Adds giscus (GitHub Discussions) comments to the end of pages and keeps the giscus theme in step with the site's color scheme.</summary>
[System.Diagnostics.DebuggerDisplay("CommentsPlugin: {Name}")]
public sealed class CommentsPlugin : IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Output path of the stylesheet.</summary>
    private static readonly FilePath StylesheetFilePath = new("assets/extensions/comments.css");

    /// <summary>Output path of the script.</summary>
    private static readonly FilePath ScriptFilePath = new("assets/extensions/comments.js");

    /// <summary>Stylesheet bytes.</summary>
    private static readonly byte[] CssBytes = [.. CommentsAssets.Css];

    /// <summary>Script bytes.</summary>
    private static readonly byte[] JsBytes = [.. CommentsAssets.Script];

    /// <summary>Configured options.</summary>
    private readonly CommentsOptions _options;

    /// <summary>Initializes a new instance of the <see cref="CommentsPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public CommentsPlugin(CommentsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "comments"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Late);

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => [(StylesheetFilePath, CssBytes), (ScriptFilePath, JsBytes)];

    /// <summary>Gets the stylesheet link and script tag written into every page head.</summary>
    private static ReadOnlySpan<byte> HeadBytes =>
        """
        <link rel="stylesheet" href="/assets/extensions/comments.css">
        <script defer src="/assets/extensions/comments.js"></script>

        """u8;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => true;

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        var output = context.Output;
        output.Write(context.Html);
        if (!IsEnabled(context.Source))
        {
            return;
        }

        output.Write("\n<section class=\"nd-comments\" data-nd-comments"u8);
        WriteAttribute(output, " data-repo=\""u8, _options.Repo);
        WriteAttribute(output, " data-repo-id=\""u8, _options.RepoId);
        WriteAttribute(output, " data-category=\""u8, _options.Category);
        WriteAttribute(output, " data-category-id=\""u8, _options.CategoryId);
        WriteAttribute(output, " data-mapping=\""u8, _options.Mapping);
        WriteAttribute(output, " data-strict=\""u8, _options.Strict ? "1"u8 : "0"u8);
        WriteAttribute(output, " data-reactions-enabled=\""u8, _options.ReactionsEnabled ? "1"u8 : "0"u8);
        WriteAttribute(output, " data-input-position=\""u8, _options.InputPosition);
        WriteAttribute(output, " data-lang=\""u8, _options.Language);
        WriteAttribute(output, " data-loading=\""u8, _options.Loading);
        WriteAttribute(output, " data-nd-theme=\""u8, _options.Theme);
        WriteAttribute(output, " data-nd-dark-theme=\""u8, _options.DarkTheme);
        output.Write("></section>\n"u8);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(HeadBytes);

    /// <summary>Writes one escaped attribute, opening with <paramref name="opener"/> and closing the quote.</summary>
    /// <param name="output">UTF-8 sink.</param>
    /// <param name="opener">UTF-8 text from the leading space through the opening quote.</param>
    /// <param name="value">UTF-8 attribute value.</param>
    private static void WriteAttribute(IBufferWriter<byte> output, ReadOnlySpan<byte> opener, ReadOnlySpan<byte> value)
    {
        output.Write(opener);
        XmlEntityEscaper.WriteEscaped(output, value, XmlEntityEscaper.Mode.HtmlAttribute);
        output.Write("\""u8);
    }

    /// <summary>Decides whether the page gets comments from its <c>comments</c> frontmatter key and the site default.</summary>
    /// <param name="source">UTF-8 Markdown source of the page.</param>
    /// <returns>True when comments are shown.</returns>
    private bool IsEnabled(ReadOnlySpan<byte> source)
    {
        var value = FrontmatterValueExtractor.GetScalar(source, "comments"u8);
        if (value.SequenceEqual("false"u8) || value.SequenceEqual("False"u8))
        {
            return false;
        }

        return value.SequenceEqual("true"u8) || value.SequenceEqual("True"u8) || _options.EnabledByDefault;
    }
}
