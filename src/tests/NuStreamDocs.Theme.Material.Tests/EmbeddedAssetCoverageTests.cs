// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Theme.Common;

namespace NuStreamDocs.Theme.Material.Tests;

/// <summary>Coverage for EmbeddedAsset.ToResourceName.</summary>
public class EmbeddedAssetCoverageTests
{
    /// <summary>Namespace prefix used by the reflection fixture.</summary>
    private const string FixtureNamespace = "Test.";

    /// <summary>A missing optional resource is distinguishable from a shipped page.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TryReadBytes_ReturnsNullForMissingResource()
    {
        await Assert.That(EmbeddedAsset.TryReadBytes("404.md")).IsNotNull();
        await Assert.That(EmbeddedAsset.TryReadBytes("missing-optional-page.md")).IsNull();
    }

    /// <summary>ToResourceName produces a non-empty resource path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ToResourceNameProducesPath()
    {
        var name = EmbeddedAsset.ToResourceName("css/site.css");
        await Assert.That(name).IsNotNull();
        await Assert.That(name.Length).IsGreaterThan(0);
    }

    /// <summary>The vendored upstream script already opens search on the <c>/</c> and <c>s</c> keys.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task VendoredScriptKeepsSearchShortcut()
    {
        var js = System.Text.Encoding.UTF8.GetString(EmbeddedAsset.ReadBytes("assets/javascripts/material.min.js"));
        await Assert.That(js).Contains("case\"f\":case\"s\":case\"/\":");
    }

    /// <summary>Long Unicode names and malformed UTF-16 use the same UTF-8 translation as shorter paths.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadBytes_UsesTranslatedManifestNameAndHandlesShortReads()
    {
        const int characterCount = 400;
        const int declaredLength = 3;
        var segment = new string('λ', characterCount);
        FilePath path = $"@a-dir/{segment}/file@-\uD800.css";
        var assembly = new ShortAssetAssembly(declaredLength);

        var bytes = EmbeddedAssetLoader.ReadBytes(assembly, FixtureNamespace, path);

        await Assert.That(bytes.AsSpan().SequenceEqual("ab\0"u8)).IsTrue();
        await Assert.That(assembly.ResourceName).IsEqualTo($"Test.Templates._a_dir.{segment}.file@-\uFFFD.css");
        await Assert.That(Encoding.UTF8.GetString(EmbeddedAssetLoader.ToResourceName(FixtureNamespace, path))).IsEqualTo(assembly.ResourceName);
    }

    /// <summary>The public resource-name helper rejects default or blank components.</summary>
    /// <param name="hasPrefix">Whether the invalid component is the path instead of the prefix.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ToResourceName_RejectsEmptyComponents(bool hasPrefix)
    {
        ApiCompatString prefix = hasPrefix ? FixtureNamespace : default;
        var path = hasPrefix ? default : new FilePath("some/file.css");

        await Assert.That(() => EmbeddedAssetLoader.ToResourceName(prefix, path)).Throws<ArgumentException>();
    }

    /// <summary>Supplies an asset via the extensible reflection assembly contract.</summary>
    /// <param name="declaredLength">Length advertised independently of actual readable bytes.</param>
    private sealed class ShortAssetAssembly(int declaredLength) : Assembly
    {
        /// <summary>Gets the name requested by the reader.</summary>
        public string? ResourceName { get; private set; }

        /// <inheritdoc/>
        public override Stream GetManifestResourceStream(string name)
        {
            ResourceName = name;
            return new ShortAssetStream(declaredLength);
        }
    }

    /// <summary>Reports a known length but only supplies two bytes, one per read.</summary>
    /// <param name="declaredLength">Length advertised to the resource reader.</param>
    private sealed class ShortAssetStream(int declaredLength) : MemoryStream("ab"u8.ToArray())
    {
        /// <inheritdoc/>
        public override long Length => declaredLength;

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(1, count));
    }
}
