// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.ExternalLinks.Tests;

/// <summary>Tests host extraction from URLs used by the external links plugin.</summary>
public class ExternalLinkHostTests
{
    /// <summary>Verifies an address in brackets keeps its colons and drops its port.</summary>
    /// <param name="url">The URL with a bracketed host.</param>
    /// <param name="expectedHost">The expected host.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("https://[2001:db8::1]:8080/a", "[2001:db8::1]")]
    [Arguments("https://[2001:db8::1", "[2001:db8::1")]
    public async Task TryGetHost_BracketedAddress_KeepsAddressColons(string url, string expectedHost)
    {
        var found = ExternalLinkHost.TryGetHost(Encoding.UTF8.GetBytes(url), out var host);
        var actualHost = Encoding.UTF8.GetString(host);
        await Assert.That(found).IsTrue();
        await Assert.That(actualHost).IsEqualTo(expectedHost);
    }

    /// <summary>Verifies that a URL with no host is rejected even if it specifies a port.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryGetHost_EmptyHost_ReturnsFalse()
    {
        var found = ExternalLinkHost.TryGetHost("http://:8080/"u8, out _);
        await Assert.That(found).IsFalse();
    }
}
