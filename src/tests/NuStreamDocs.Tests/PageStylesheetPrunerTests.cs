// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Tests for <see cref="PageStylesheetPruner"/>.</summary>
public class PageStylesheetPrunerTests
{
    /// <summary>Gets the path the tab plugin's link ends with.</summary>
    private static ReadOnlySpan<byte> TabsPath => "assets/extensions/tabs.css"u8;

    /// <summary>Gets the markup a tab group writes.</summary>
    private static ReadOnlySpan<byte> TabsMarker => "tabbed-set"u8;

    /// <summary>A link is unused when the body has no marker, whatever the href prefix.</summary>
    /// <param name="link">Link element as the theme writes it.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\">")]
    [Arguments("<link rel=\"stylesheet\" href=\"../../assets/extensions/tabs.css\">")]
    [Arguments("<LINK rel=\"stylesheet\" href='assets/extensions/tabs.css'>")]
    public async Task LinkIsUnusedWithoutMarker(string link)
    {
        var unused = IsUnused($"<html><head>{link}</head><body><p>plain</p></body></html>");
        await Assert.That(unused).IsTrue();
    }

    /// <summary>A body that uses the markup keeps the link.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LinkIsUsedWithMarker()
    {
        var unused = IsUnused("<html><head><link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\"></head><body><div class=\"tabbed-set\"></div></body></html>");
        await Assert.That(unused).IsFalse();
    }

    /// <summary>A page without the link, a longer file name sharing the suffix, a non-link element, or no body is left alone.</summary>
    /// <param name="html">Page HTML.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<html><head></head><body><p>x</p></body></html>")]
    [Arguments("<html><head><link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css.map\"></head><body></body></html>")]
    [Arguments("<html><head><script src=\"/assets/extensions/tabs.css\"></script></head><body></body></html>")]
    [Arguments("<link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\"><p>fragment</p>")]
    public async Task NothingToRemove(string html)
    {
        var unused = IsUnused(html);
        await Assert.That(unused).IsFalse();
    }

    /// <summary>The link and its trailing newline are removed and everything else is kept.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RemovesOnlyTheLink()
    {
        var output = new ArrayBufferWriter<byte>();
        PageStylesheetPruner.WriteWithoutLink(
            "<html><head><link rel=\"stylesheet\" href=\"a.css\">\n<link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\">\n<title>T</title></head><body><p>x</p></body></html>"u8,
            TabsPath,
            output);

        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan))
            .IsEqualTo("<html><head><link rel=\"stylesheet\" href=\"a.css\">\n<title>T</title></head><body><p>x</p></body></html>");
    }

    /// <summary>Checks <paramref name="html"/> against the tab plugin's path and marker.</summary>
    /// <param name="html">Page HTML.</param>
    /// <returns>True when the tab stylesheet link is unused.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsUnused(string html) =>
        PageStylesheetPruner.IsUnused(Encoding.UTF8.GetBytes(html), TabsPath, TabsMarker);
}
