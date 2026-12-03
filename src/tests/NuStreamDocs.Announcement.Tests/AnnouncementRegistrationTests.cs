// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Building;

namespace NuStreamDocs.Announcement.Tests;

/// <summary>Registration tests for the <c>UseAnnouncement</c> builder extensions.</summary>
public class AnnouncementRegistrationTests
{
    /// <summary>The parameterless overload registers a page-only plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAnnouncementRegisters() =>
        await Assert.That(new DocBuilder().UseAnnouncement()).IsTypeOf<DocBuilder>();

    /// <summary>The options overload registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAnnouncementOptionsRegisters() =>
        await Assert.That(new DocBuilder().UseAnnouncement(AnnouncementOptions.PageOnly)).IsTypeOf<DocBuilder>();

    /// <summary>The byte-array overload registers a dismissible bar.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAnnouncementByteArraysRegisters() =>
        await Assert.That(new DocBuilder().UseAnnouncement([.. "v1"u8], [.. "Hello"u8])).IsTypeOf<DocBuilder>();

    /// <summary>The span overload registers a dismissible bar.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAnnouncementSpansRegisters() =>
        await Assert.That(new DocBuilder().UseAnnouncement("v1"u8, "Hello"u8)).IsTypeOf<DocBuilder>();
}
