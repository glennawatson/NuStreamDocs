// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Html;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Arithmatex.MathJax;

/// <summary>Loads MathJax to typeset Arithmatex output client-side.</summary>
[System.Diagnostics.DebuggerDisplay("MathJaxPlugin: {Name}")]
public sealed class MathJaxPlugin : IPlugin, IHeadExtraProvider
{
    /// <summary>Reserves enough space for a typical MathJax head fragment.</summary>
    private const int InitialHeadCapacity = 512;

    /// <summary>Immutable head fragment shared by default installations.</summary>
    private static readonly byte[] DefaultHeadExtra = ComposeHead(MathJaxOptions.Default);

    /// <summary>Pre-encoded UTF-8 head fragment computed once at construction.</summary>
    private readonly byte[] _headExtraBytes;

    /// <summary>Initializes a new instance of the <see cref="MathJaxPlugin"/> class with default options.</summary>
    public MathJaxPlugin() => _headExtraBytes = DefaultHeadExtra;

    /// <summary>Initializes a new instance of the <see cref="MathJaxPlugin"/> class.</summary>
    /// <param name="options">Plugin options.</param>
    public MathJaxPlugin(in MathJaxOptions options) => _headExtraBytes = ComposeHead(options);

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "mathjax"u8;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(_headExtraBytes);

    /// <summary>Builds the inline-config + async-loader head fragment for the given options.</summary>
    /// <param name="options">Plugin options.</param>
    /// <returns>UTF-8 head fragment bytes.</returns>
    private static byte[] ComposeHead(in MathJaxOptions options)
    {
        var loader = options.LoaderUrl.IsEmpty ? MathJaxOptions.Default.LoaderUrl : options.LoaderUrl;
        var processClass = options.ProcessHtmlClass.IsEmpty ? MathJaxOptions.Default.ProcessHtmlClass : options.ProcessHtmlClass;
        var ignoreClass = options.IgnoreHtmlClass.IsEmpty ? MathJaxOptions.Default.IgnoreHtmlClass : options.IgnoreHtmlClass;

        using var head = PageBuilderPool.Rent(InitialHeadCapacity);
        var writer = head.Writer;

        // MathJax reads this configuration before the loader executes.
        writer.Write("""<script>window.MathJax={tex:{inlineMath:[['\\(','\\)']],displayMath:[['\\[','\\]']],"""u8);
        writer.Write("processEscapes:true,processEnvironments:true},options:{ignoreHtmlClass:'"u8);
        WriteScriptString(writer, ignoreClass.ToStringValue().AsSpan());
        writer.Write("',processHtmlClass:'"u8);
        WriteScriptString(writer, processClass.ToStringValue().AsSpan());
        writer.Write("'}};document.addEventListener('nstd:page-load',function(){if(window.MathJax&&window.MathJax.typesetPromise){"u8);
        writer.Write("window.MathJax.typesetPromise();}});</script><script src=\""u8);

        using var url = PageBuilderPool.Rent();
        Utf8StringWriter.Write(url.Writer, loader.Value);
        HtmlEscape.EscapeAttribute(url.Writer.WrittenSpan, writer);
        writer.Write("\" async></script>"u8);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Writes regex text inside a single-quoted JavaScript string embedded in HTML.</summary>
    /// <param name="writer">UTF-8 destination.</param>
    /// <param name="pattern">Regex pattern text.</param>
    private static void WriteScriptString(ArrayBufferWriter<byte> writer, ReadOnlySpan<char> pattern)
    {
        var start = 0;
        for (var index = 0; index < pattern.Length; index++)
        {
            var escape = pattern[index] switch
            {
                '\\' => @"\\"u8,
                '\'' => @"\'"u8,
                '<' => @"\u003c"u8,
                '\r' => @"\r"u8,
                '\n' => @"\n"u8,
                '\u2028' => @"\u2028"u8,
                '\u2029' => @"\u2029"u8,
                _ => ReadOnlySpan<byte>.Empty,
            };
            if (escape.IsEmpty)
            {
                continue;
            }

            WriteUnescapedPatternRun(writer, pattern[start..index]);
            writer.Write(escape);
            start = index + 1;
        }

        WriteUnescapedPatternRun(writer, pattern[start..]);
    }

    /// <summary>Copies a plain run of regex text to the UTF-8 head fragment.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="text">Contiguous text requiring no JavaScript escapes.</param>
    private static void WriteUnescapedPatternRun(ArrayBufferWriter<byte> writer, ReadOnlySpan<char> text)
    {
        var output = writer.GetSpan(Encoding.UTF8.GetMaxByteCount(text.Length));
        writer.Advance(Encoding.UTF8.GetBytes(text, output));
    }
}
