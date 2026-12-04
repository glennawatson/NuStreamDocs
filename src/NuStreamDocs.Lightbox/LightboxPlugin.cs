// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Lightbox;

/// <summary>Pulls in glightbox CSS/JS and optionally wraps content images in lightbox triggers.</summary>
[System.Diagnostics.DebuggerDisplay("LightboxPlugin: {Name}")]
public sealed class LightboxPlugin : IPagePostRenderPlugin, IHeadExtraProvider
{
    /// <summary>Configured options.</summary>
    private readonly LightboxOptions _options;

    /// <summary>Initializes a new instance of the <see cref="LightboxPlugin"/> class with default options.</summary>
    public LightboxPlugin()
        : this(LightboxOptions.Default)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LightboxPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public LightboxPlugin(LightboxOptions options) => _options = options;

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "lightbox"u8;

    /// <inheritdoc/>
    public PluginPriority PostRenderPriority => new(PluginBand.Late);

    /// <inheritdoc/>
    public bool NeedsRewrite(ReadOnlySpan<byte> html) => _options.WrapImages && html.IndexOf("<img "u8) >= 0;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PostRender(in PagePostRenderContext context) =>
        ImageWrapper.Rewrite(context.Html, _options.Selector, context.Output);

    /// <inheritdoc/>
    public void WriteHeadExtra(IBufferWriter<byte> writer)
    {
        var stylesheetUrl = _options.StylesheetUrl.AsSpan();
        if (!stylesheetUrl.IsEmpty)
        {
            HeadExtraWriter.WriteUtf8(writer, "<link rel=\"stylesheet\" href=\""u8);
            HeadExtraWriter.WriteUtf8(writer, stylesheetUrl);
            HeadExtraWriter.WriteUtf8(writer, "\">\n"u8);
        }

        var scriptUrl = _options.ScriptUrl.AsSpan();
        if (scriptUrl.IsEmpty)
        {
            return;
        }

        HeadExtraWriter.WriteUtf8(writer, "<script defer src=\""u8);
        HeadExtraWriter.WriteUtf8(writer, scriptUrl);
        HeadExtraWriter.WriteUtf8(writer, "\"></script>\n"u8);
        HeadExtraWriter.WriteUtf8(
            writer,
            "<script>(function(){var lb=null;function init(){if(!window.GLightbox){return;}if(lb&&lb.destroy){lb.destroy();}lb=GLightbox({selector:'."u8);
        HeadExtraWriter.WriteUtf8(writer, _options.Selector);
        HeadExtraWriter.WriteUtf8(
            writer,
            "'});}document.addEventListener('DOMContentLoaded',init);document.addEventListener('nstd:page-load',init);})();</script>\n"u8);
    }
}
