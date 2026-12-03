// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Feedback;

/// <summary>Adds a "Was this page helpful?" widget to the end of every page and reports the answer to the analytics the page loads.</summary>
[System.Diagnostics.DebuggerDisplay("FeedbackPlugin: {Name}")]
public sealed class FeedbackPlugin : IPagePostRenderPlugin, IStaticAssetProvider, IHeadExtraProvider
{
    /// <summary>Output path of the stylesheet.</summary>
    private static readonly FilePath StylesheetFilePath = new("assets/extensions/feedback.css");

    /// <summary>Output path of the script.</summary>
    private static readonly FilePath ScriptFilePath = new("assets/extensions/feedback.js");

    /// <summary>Stylesheet bytes.</summary>
    private static readonly byte[] CssBytes = [.. FeedbackAssets.Css];

    /// <summary>Script bytes.</summary>
    private static readonly byte[] JsBytes = [.. FeedbackAssets.Script];

    /// <summary>Configured options.</summary>
    private readonly FeedbackOptions _options;

    /// <summary>Initializes a new instance of the <see cref="FeedbackPlugin"/> class with default options.</summary>
    public FeedbackPlugin()
        : this(FeedbackOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="FeedbackPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public FeedbackPlugin(FeedbackOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "feedback"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Late);

    /// <inheritdoc/>
    public (FilePath Path, byte[] Bytes)[] StaticAssets => [(StylesheetFilePath, CssBytes), (ScriptFilePath, JsBytes)];

    /// <summary>Gets the stylesheet link and script tag written into every page head.</summary>
    private static ReadOnlySpan<byte> HeadBytes =>
        """
        <link rel="stylesheet" href="/assets/extensions/feedback.css">
        <script defer src="/assets/extensions/feedback.js"></script>

        """u8;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => true;

    /// <inheritdoc/>
    public void PostRender(in PagePostRenderContext context)
    {
        var output = context.Output;
        output.Write(context.Html);
        if (IsHidden(context.Source))
        {
            return;
        }

        output.Write("\n<aside class=\"nd-feedback\" data-nd-feedback data-thanks=\""u8);
        XmlEntityEscaper.WriteEscaped(output, _options.ThankYouText, XmlEntityEscaper.Mode.HtmlAttribute);
        if (_options.NotHelpfulLinkTemplate is [_, ..])
        {
            output.Write("\" data-link-template=\""u8);
            XmlEntityEscaper.WriteEscaped(output, _options.NotHelpfulLinkTemplate, XmlEntityEscaper.Mode.HtmlAttribute);
            output.Write("\" data-link-text=\""u8);
            XmlEntityEscaper.WriteEscaped(output, _options.NotHelpfulLinkText, XmlEntityEscaper.Mode.HtmlAttribute);
        }

        output.Write("\">\n<p class=\"nd-feedback__title\">"u8);
        XmlEntityEscaper.WriteEscaped(output, _options.Title, XmlEntityEscaper.Mode.Xml);
        output.Write("</p>\n<div class=\"nd-feedback__buttons\">\n"u8);
        WriteButton(output, "1"u8, _options.HelpfulLabel);
        WriteButton(output, "0"u8, _options.NotHelpfulLabel);
        output.Write("</div>\n<p class=\"nd-feedback__note\" role=\"status\" aria-live=\"polite\" hidden></p>\n</aside>\n"u8);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(HeadBytes);

    /// <summary>Determines whether the page's frontmatter turns the widget off with <c>feedback: false</c>.</summary>
    /// <param name="source">UTF-8 Markdown source of the page.</param>
    /// <returns>True when the page opts out.</returns>
    private static bool IsHidden(ReadOnlySpan<byte> source)
    {
        var value = FrontmatterValueExtractor.GetScalar(source, "feedback"u8);
        return value.SequenceEqual("false"u8) || value.SequenceEqual("False"u8);
    }

    /// <summary>Writes one answer button.</summary>
    /// <param name="output">UTF-8 sink.</param>
    /// <param name="value">UTF-8 answer value, <c>1</c> for helpful and <c>0</c> for not helpful.</param>
    /// <param name="label">UTF-8 button text, which is also its accessible name.</param>
    private static void WriteButton(IBufferWriter<byte> output, ReadOnlySpan<byte> value, ReadOnlySpan<byte> label)
    {
        output.Write("<button type=\"button\" class=\"nd-feedback__button\" data-nd-feedback-value=\""u8);
        output.Write(value);
        output.Write("\">"u8);
        XmlEntityEscaper.WriteEscaped(output, label, XmlEntityEscaper.Mode.Xml);
        output.Write("</button>\n"u8);
    }
}
