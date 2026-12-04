// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Building;

namespace NuStreamDocs.Announcement.Tests;

/// <summary>Registration tests for the <c>UseAnnouncement</c> builder extensions.</summary>
public class AnnouncementRegistrationTests
{
    /// <summary>Gets the site announcement used to test registration.</summary>
    private static ReadOnlySpan<byte> AnnouncementContent => "Hello"u8;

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
    public async Task UseAnnouncementByteArraysRegisters()
    {
        var builder = new DocBuilder();

        await Assert.That(builder.UseAnnouncement("v1"u8.ToArray(), AnnouncementContent.ToArray())).IsSameReferenceAs(builder);
    }

    /// <summary>Rejects null arguments to the byte-array overload before building options.</summary>
    /// <param name="missingId">True when the id is missing; false when the content is missing.</param>
    /// <param name="parameterName">Name of the rejected argument.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(true, "id")]
    [Arguments(false, "content")]
    public async Task UseAnnouncement_NullByteArrayArgument_Throws(bool missingId, string parameterName)
    {
        var id = missingId ? null : "v1"u8.ToArray();
        var content = missingId ? AnnouncementContent.ToArray() : null;

        var error = await Assert.That(() => new DocBuilder().UseAnnouncement(id!, content!)).Throws<ArgumentNullException>();
        await Assert.That(error?.ParamName).IsEqualTo(parameterName);
    }

    /// <summary>The span overload registers a dismissible bar.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseAnnouncementSpansRegisters() =>
        await Assert.That(new DocBuilder().UseAnnouncement("v1"u8, AnnouncementContent)).IsTypeOf<DocBuilder>();
}
