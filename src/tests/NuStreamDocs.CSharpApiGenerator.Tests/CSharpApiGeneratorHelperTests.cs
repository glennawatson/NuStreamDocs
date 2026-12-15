// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SourceDocParser;
using SourceDocParser.Model;
using SourceDocParser.NuGet.Infrastructure;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Direct tests for the previously private helpers in CSharpApiGenerator and AssemblySourceFactory.</summary>
public class CSharpApiGeneratorHelperTests
{
    /// <summary>Cache Directory used by the test cases.</summary>
    private const string CacheDirectory = "/cache";

    /// <summary>Target Framework used by the test cases.</summary>
    private const string TargetFramework = "net10.0";

    /// <summary>Package Count used by the test cases.</summary>
    private const int PackageCount = 2;

    /// <summary>Package name used by offline fixtures.</summary>
    private const string FixturePackage = "Fixture";

    /// <summary>DescribeInput renders each shape with its diagnostic shape.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DescribeInputShapes()
    {
        await Assert.That(CSharpApiGenerator.DescribeInput(new NuGetManifestInput("/repo", CacheDirectory)))
            .IsEqualTo("manifest:/repo");
        await Assert.That(CSharpApiGenerator.DescribeInput(new NuGetPackagesInput([new("Foo", "1.0")], CacheDirectory)))
            .IsEqualTo("packages:1");
        await Assert.That(CSharpApiGenerator.DescribeInput(new LocalAssembliesInput(TargetFramework, ["/a.dll", "/b.dll"])))
            .IsEqualTo("assemblies:2@net10.0");
        await Assert.That(CSharpApiGenerator.DescribeInput(new CustomInput(new EmptySource())))
            .IsEqualTo("custom-source");
    }

    /// <summary>DescribeInputs returns the single label when only one input.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DescribeInputsSingle()
    {
        var label = CSharpApiGenerator.DescribeInputs([new NuGetManifestInput("/r", "/c")]);
        await Assert.That(label).IsEqualTo("manifest:/r");
    }

    /// <summary>DescribeInputs joins multiple shapes with commas.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DescribeInputsMultiple()
    {
        var label = CSharpApiGenerator.DescribeInputs(
        [
            new NuGetManifestInput("/r", "/c"),
            new LocalAssembliesInput(TargetFramework, ["/x.dll"])
        ]);
        await Assert.That(label).IsEqualTo("manifest:/r,assemblies:1@net10.0");
    }

    /// <summary>An unset target framework produces an empty framework label.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DescribeInput_MissingFramework_UsesEmptySuffix() =>
        await Assert.That(CSharpApiGenerator.DescribeInput(new LocalAssembliesInput(default, []))).IsEqualTo("assemblies:0@");

    /// <summary>BuildManifestJson emits the expected nuget-packages.json shape.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildManifestJsonShape()
    {
        var bytes = AssemblySourceFactory.BuildManifestJson(
            new([new("Foo", "1.2.3"), new("Bar", "4.5")], CacheDirectory));
        var json = Encoding.UTF8.GetString(bytes);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        await Assert.That(root.GetProperty("nugetPackageOwners").GetArrayLength()).IsEqualTo(0);
        await Assert.That(root.GetProperty("tfmPreference").GetArrayLength()).IsGreaterThan(0);
        var pkgs = root.GetProperty("additionalPackages");
        await Assert.That(pkgs.GetArrayLength()).IsEqualTo(PackageCount);
        await Assert.That(pkgs[0].GetProperty("id").GetString()).IsEqualTo("Foo");
        await Assert.That(pkgs[0].GetProperty("version").GetString()).IsEqualTo("1.2.3");
    }

    /// <summary>Package versions and framework selections retain independent manifests in a shared cache.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InlinePackageInputsKeepIndependentManifests()
    {
        var cache = Path.Combine(Path.GetTempPath(), $"smkd-manifests-{Guid.NewGuid():N}");
        var first = new NuGetPackagesInput([new(FixturePackage, "1.0.0")], cache, [TargetFramework]);
        NuGetPackagesInput[] inputs =
        [
            first,
            first with { Packages = [new(FixturePackage, "2.0.0")] },
            first with { TfmPreference = ["netstandard2.0"] }
        ];
        try
        {
            foreach (var input in inputs)
            {
                using var source = AssemblySourceFactory.CreateFromPackages(input, NullLogger.Instance);
            }

            using var repeated = AssemblySourceFactory.CreateFromPackages(first, NullLogger.Instance);
            var files = Directory.GetFiles(cache, "nuget-packages.json", SearchOption.AllDirectories);
            await Assert.That(files.Length).IsEqualTo(inputs.Length);
            HashSet<string> manifests = [with(StringComparer.Ordinal)];
            foreach (var file in files)
            {
                _ = manifests.Add(await File.ReadAllTextAsync(file));
            }

            foreach (var input in inputs)
            {
                await Assert.That(manifests).Contains(Encoding.UTF8.GetString(AssemblySourceFactory.BuildManifestJson(input)));
            }
        }
        finally
        {
            Directory.Delete(cache, true);
        }
    }

    /// <summary>CreateOne dispatches to the right source per input shape.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CreateOneCustom()
    {
        EmptySource src = new();
        var resolved = AssemblySourceFactory.CreateOne(new CustomInput(src), NullLogger.Instance);
        await Assert.That(resolved).IsEqualTo(src);
    }

    /// <summary>CreateOne resolves a local-assemblies input to a LocalAssemblySource.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CreateOneLocalAssemblies()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"smkd-cln-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(dir);
        try
        {
            var resolved = AssemblySourceFactory.CreateOne(
                new LocalAssembliesInput(TargetFramework, []),
                NullLogger.Instance);
            await Assert.That(resolved).IsTypeOf<LocalAssemblySource>();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>Builds both NuGet-backed source shapes without fetching packages.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateOne_ManifestAndPackages_ConstructsSourcesOffline()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var manifestInput = new NuGetManifestInput(directory.FullName, directory.FullName);
            var packagesInput = new NuGetPackagesInput([new(FixturePackage, "1.0.0")], directory.FullName);

            var manifestSource = AssemblySourceFactory.CreateOne(manifestInput, NullLogger.Instance);
            using var manifestLifetime = (NuGetAssemblySource)manifestSource;
            var packagesSource = AssemblySourceFactory.CreateOne(packagesInput, NullLogger.Instance);
            using var packagesLifetime = (NuGetAssemblySource)packagesSource;

            await Assert.That(manifestSource).IsTypeOf<NuGetAssemblySource>();
            await Assert.That(packagesSource).IsTypeOf<NuGetAssemblySource>();
            await Assert.That(Directory.GetFiles(directory.FullName, "nuget-packages.json", SearchOption.AllDirectories)).HasSingleItem();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Rejects extensions of the input record that are not one of the supported shapes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UnrecognizedInput_ReportsItsShapeAndRejectsDiscovery()
    {
        var input = new UnrecognizedInput(new LocalAssembliesInput(TargetFramework, []));
        var options = CSharpApiGeneratorOptions.From(input);

        await Assert.That(CSharpApiGenerator.DescribeInput(input)).IsEqualTo(nameof(UnrecognizedInput));
        await Assert.That(options.Validate).Throws<ArgumentException>();
        await Assert.That(() => AssemblySourceFactory.CreateOne(input, NullLogger.Instance)).Throws<ArgumentException>();
    }

    /// <summary>Escapes raw generic angle brackets inside Markdown link labels while leaving inline code, HTML close tags, and fenced code untouched.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ApiMarkdownLinkSanitizer_EscapesGenericTypeLinkLabelsOnly()
    {
        var input = """
            Returns [IEnumerable<string>](https://docs.test/ienumerable), [IViewFor<A>][T:ReactiveUI.IViewFor_1], and [IDictionary<string, byte[]>](https://docs.test/dict).
            Preserves [`IObservable<T>`](https://docs.test/code) and [<code>Foo</code>](https://docs.test/html).

            ```csharp
            // [Untouched<A, B>](https://docs.test/fence)
            ```
            """u8.ToArray();

        var sanitized = System.Text.Encoding.UTF8.GetString(ApiMarkdownLinkSanitizer.EscapeLinkLabelAngles(input));

        await Assert.That(sanitized).Contains("[IEnumerable&lt;string&gt;](https://docs.test/ienumerable)");
        await Assert.That(sanitized).Contains("[IViewFor&lt;A&gt;][T:ReactiveUI.IViewFor_1]");
        await Assert.That(sanitized).Contains("[IDictionary&lt;string, byte[]&gt;](https://docs.test/dict)");
        await Assert.That(sanitized).Contains("[`IObservable<T>`](https://docs.test/code)");
        await Assert.That(sanitized).Contains("[<code>Foo</code>](https://docs.test/html)");
        await Assert.That(sanitized).Contains("// [Untouched<A, B>](https://docs.test/fence)");

        var plain = "Plain paragraph with [normal link](/docs) and no generic labels."u8.ToArray();
        await Assert.That(ReferenceEquals(ApiMarkdownLinkSanitizer.EscapeLinkLabelAngles(plain), plain)).IsTrue();
    }

    /// <summary>Stub IAssemblySource that yields no groups.</summary>
    private sealed class EmptySource : IAssemblySource
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IAsyncEnumerable<AssemblyGroup> DiscoverAsync() => DiscoverAsync(CancellationToken.None);

        /// <inheritdoc/>
        public async IAsyncEnumerable<AssemblyGroup> DiscoverAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            yield break;
        }
    }

    /// <summary>An unsupported extension through the record's protected copy constructor.</summary>
    /// <param name="Original">Input providing the base record to copy.</param>
    private sealed record UnrecognizedInput(CSharpApiGeneratorInput Original) : CSharpApiGeneratorInput(Original);
}
