// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Optimize.Tests;

/// <summary>Tests for <see cref="CssMinifier"/> and <see cref="JsLineMinifier"/>.</summary>
public class AssetMinifierTests
{
    /// <summary>Length of a comment opener or closer.</summary>
    private const int CommentMarkerLength = 2;

    /// <summary>The theme stylesheet must shrink to under this many bytes per 100 of the source.</summary>
    private const int MaxCssPercentAfterMinify = 75;

    /// <summary>Divisor for a percentage.</summary>
    private const int Percent = 100;

    /// <summary>CSS whitespace and comments go where they have no meaning, and the rest is kept.</summary>
    /// <param name="css">Input.</param>
    /// <param name="expected">Minified output.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(".a {\n  color: red;\n  margin: 0 auto;\n}\n", ".a{color:red;margin:0 auto}")]
    [Arguments("/* note */\n.a, .b > .c { top: 0; }", ".a,.b>.c{top:0}")]
    [Arguments(".a :hover { width: calc(100% - 2rem); }", ".a :hover{width:calc(100% - 2rem)}")]
    [Arguments("@media (min-width: 40em) and (max-width: 60em) { .a { color: red !important; } }", "@media (min-width:40em) and (max-width:60em){.a{color:red!important}}")]
    [Arguments(".a::after { content: \"a  ;  }\"; }", ".a::after{content:\"a  ;  }\"}")]
    [Arguments("/*! keep */ .a { b: c }", "/*! keep */.a{b:c}")]
    [Arguments(".a{color:var(--x, rgba(0, 0, 0, .5))}", ".a{color:var(--x,rgba(0,0,0,.5))}")]
    public async Task MinifiesCss(string css, string expected)
    {
        var output = new ArrayBufferWriter<byte>();
        CssMinifier.Minify(Encoding.UTF8.GetBytes(css), output);
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo(expected);
    }

    /// <summary>JavaScript loses indentation, blank lines and whole-line comments, and keeps every code line.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MinifiesJsLines()
    {
        var output = new ArrayBufferWriter<byte>();

        var minified = JsLineMinifier.TryMinify(
            "/* header\n   `quoted` in a comment */\n(function () {\n    // set up\n\n    var a = 1; // trailing\n    /*! license */\n    var s = 'x\\\n    y';\n})();\n"u8,
            output);

        await Assert.That(minified).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan))
            .IsEqualTo("(function () {\nvar a = 1; // trailing\n/*! license */\nvar s = 'x\\\n    y';\n})();\n");
    }

    /// <summary>The Material 3 theme's own stylesheet and script shrink and keep the same braces, brackets and statements.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MinifiesThemeAssetsWithoutChangingStructure()
    {
        var assets = Path.Combine(SourceRoot(), "NuStreamDocs.Theme.Material3", "Templates", "assets");
        var css = await File.ReadAllBytesAsync(Path.Combine(assets, "stylesheets", "material3.css"));
        var js = await File.ReadAllBytesAsync(Path.Combine(assets, "javascripts", "material3.js"));
        var cssOut = new ArrayBufferWriter<byte>();
        var jsOut = new ArrayBufferWriter<byte>();

        CssMinifier.Minify(css, cssOut);
        var jsMinified = JsLineMinifier.TryMinify(js, jsOut);

        await Assert.That(cssOut.WrittenCount).IsLessThan(css.Length * MaxCssPercentAfterMinify / Percent);
        await Assert.That(Count(cssOut.WrittenSpan, (byte)'{')).IsEqualTo(Count(cssOut.WrittenSpan, (byte)'}'));
        await Assert.That(Count(cssOut.WrittenSpan, (byte)'{')).IsEqualTo(Count(css, (byte)'{') - CountInComments(css, (byte)'{'));
        await Assert.That(jsMinified).IsTrue();
        await Assert.That(jsOut.WrittenCount).IsLessThan(js.Length);
        await Assert.That(Count(jsOut.WrittenSpan, (byte)'{')).IsEqualTo(Count(jsOut.WrittenSpan, (byte)'}'));
    }

    /// <summary>Code with a template literal is left alone, because its indentation may be part of a string.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeavesTemplateLiteralCodeAlone()
    {
        var output = new ArrayBufferWriter<byte>();

        var minified = JsLineMinifier.TryMinify("var a = `\n    keep`;\n"u8, output);

        await Assert.That(minified).IsFalse();
        await Assert.That(output.WrittenCount).IsEqualTo(0);
    }

    /// <summary>The plugin rewrites stylesheets and scripts, and skips already-minified and other files.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PluginMinifiesOnlyUnminifiedAssets()
    {
        var root = Directory.CreateTempSubdirectory("asset-minify-");
        try
        {
            var stylesheet = Path.Combine(root.FullName, "a.css");
            var minified = Path.Combine(root.FullName, "b.min.css");
            var page = Path.Combine(root.FullName, "c.html");
            await File.WriteAllTextAsync(stylesheet, ".a {\n  color: red;\n}\n");
            await File.WriteAllTextAsync(minified, ".b {\n  color: red;\n}\n");
            await File.WriteAllTextAsync(page, "<p>  keep  </p>");

            var removed = await AssetMinifyPlugin.MinifyFileAsync((NuStreamDocs.Common.FilePath)stylesheet, CancellationToken.None);
            var skippedMin = await AssetMinifyPlugin.MinifyFileAsync((NuStreamDocs.Common.FilePath)minified, CancellationToken.None);
            var skippedHtml = await AssetMinifyPlugin.MinifyFileAsync((NuStreamDocs.Common.FilePath)page, CancellationToken.None);

            await Assert.That(removed).IsGreaterThan(0);
            await Assert.That(await File.ReadAllTextAsync(stylesheet)).IsEqualTo(".a{color:red}");
            await Assert.That(skippedMin).IsEqualTo(0);
            await Assert.That(skippedHtml).IsEqualTo(0);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Returns the <c>src</c> folder, found from this source file's path.</summary>
    /// <param name="sourcePath">Compiler-supplied path of this file.</param>
    /// <returns>The <c>src</c> folder.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string SourceRoot([CallerFilePath] string sourcePath = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourcePath)!, "..", ".."));

    /// <summary>Counts <paramref name="b"/> in <paramref name="bytes"/>.</summary>
    /// <param name="bytes">Bytes.</param>
    /// <param name="b">Byte to count.</param>
    /// <returns>The count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Count(ReadOnlySpan<byte> bytes, byte b) => bytes.Count(b);

    /// <summary>Counts <paramref name="b"/> inside <c>/* */</c> comments.</summary>
    /// <param name="bytes">CSS bytes.</param>
    /// <param name="b">Byte to count.</param>
    /// <returns>The count.</returns>
    private static int CountInComments(ReadOnlySpan<byte> bytes, byte b)
    {
        var count = 0;
        var rest = bytes;
        while (rest.IndexOf("/*"u8) is var open and >= 0)
        {
            rest = rest[open..];
            var close = rest.IndexOf("*/"u8);
            var comment = close < 0 ? rest : rest[..close];
            count += comment.Count(b);
            rest = close < 0 ? default : rest[(close + CommentMarkerLength)..];
        }

        return count;
    }
}
