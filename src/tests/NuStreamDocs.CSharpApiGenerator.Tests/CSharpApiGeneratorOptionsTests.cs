// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using SourceDocParser.Zensical.Options;
using SourceDocParser.Zensical.Routing;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Behavior tests for <c>CSharpApiGeneratorOptions</c>.</summary>
public class CSharpApiGeneratorOptionsTests
{
    /// <summary>Repository Directory used by the test cases.</summary>
    private const string RepositoryDirectory = "/repo";

    /// <summary>Cache Directory used by the test cases.</summary>
    private const string CacheDirectory = "/cache";

    /// <summary>Target Framework used by the test cases.</summary>
    private const string TargetFramework = "net10.0";

    /// <summary>Input Count used by the test cases.</summary>
    private const int InputCount = 2;

    /// <summary>Member threshold used to test emitter projection.</summary>
    private const int ConfiguredMemberThreshold = 4;

    /// <summary>Page budget used to test emitter projection.</summary>
    private const int ConfiguredPageBudget = 500;

    /// <summary>Invalid negative page budget.</summary>
    private const int NegativePageBudget = -5;

    /// <summary>Out-of-range page layout value.</summary>
    private const ZensicalPageLayout UnknownLayout = (ZensicalPageLayout)99;

    /// <summary>Out-of-range inline member style value.</summary>
    private const ZensicalInlineMemberStyle UnknownInlineStyle = (ZensicalInlineMemberStyle)99;

    /// <summary>The factory uses the documented default subdirectory.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DefaultSubdirectoryIsApi()
    {
        var options = CSharpApiGeneratorOptions.FromManifest(RepositoryDirectory, CacheDirectory);
        await Assert.That(options.OutputMarkdownSubdirectory)
            .IsEqualTo(CSharpApiGeneratorOptions.DefaultOutputSubdirectory);
        await Assert.That(options.OutputMarkdownSubdirectory).IsEqualTo("api");
    }

    /// <summary><c>CSharpApiGeneratorOptions.Validate</c> rejects empty / whitespace-only values.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ValidateRejectsEmptyFields()
    {
        await Assert.That(static () => CSharpApiGeneratorOptions.FromManifest(string.Empty, CacheDirectory).Validate())
            .Throws<ArgumentException>();
        await Assert.That(static () => CSharpApiGeneratorOptions.FromManifest(RepositoryDirectory, "  ").Validate())
            .Throws<ArgumentException>();
        await Assert.That(static () =>
                CSharpApiGeneratorOptions.FromManifest(RepositoryDirectory, CacheDirectory, string.Empty).Validate())
            .Throws<ArgumentException>();
    }

    /// <summary><c>CSharpApiGeneratorOptions.Validate</c> accepts a fully-populated manifest record.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ValidateAcceptsPopulatedManifest()
    {
        var options = CSharpApiGeneratorOptions.FromManifest(RepositoryDirectory, CacheDirectory, "reference");
        options.Validate();
        await Assert.That(options.OutputMarkdownSubdirectory).IsEqualTo("reference");
    }

    /// <summary><c>CSharpApiGeneratorOptions.FromPackages</c> validates and round-trips the package list.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FromPackagesRoundTripsList()
    {
        var options = CSharpApiGeneratorOptions.FromPackages(
            [new("ReactiveUI", "20.0.0")],
            CacheDirectory);
        options.Validate();
        await Assert.That(options.Inputs.Length).IsEqualTo(1);
        var input = options.Inputs[0];
        var packagesInput = input as NuGetPackagesInput;
        await Assert.That(packagesInput).IsNotNull();
        await Assert.That(packagesInput!.Packages.Length).IsEqualTo(1);
    }

    /// <summary><c>CSharpApiGeneratorOptions.FromAssemblies</c> validates and round-trips the dll list.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FromAssembliesRoundTripsList()
    {
        var options = CSharpApiGeneratorOptions.FromAssemblies(TargetFramework, ["/tmp/foo.dll"]);
        options.Validate();
        var input = options.Inputs[0] as LocalAssembliesInput;
        await Assert.That(input).IsNotNull();
        await Assert.That(input!.Tfm).IsEqualTo(TargetFramework);
    }

    /// <summary>Composite mode (multiple inputs) validates each entry.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FromCompositeValidatesEveryEntry()
    {
        var options = CSharpApiGeneratorOptions.From(
            new NuGetManifestInput(RepositoryDirectory, CacheDirectory),
            new LocalAssembliesInput(TargetFramework, ["/tmp/foo.dll"]));
        options.Validate();
        await Assert.That(options.Inputs.Length).IsEqualTo(InputCount);
    }

    /// <summary>Validate rejects an empty input array.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ValidateRejectsEmptyInputs()
    {
        CSharpApiGeneratorOptions options = new([], "api", CSharpApiGeneratorMode.EmitMarkdown);
        await Assert.That(options.Validate).Throws<ArgumentException>();
    }

    /// <summary>Default emitter settings match <see cref="ZensicalEmitterOptions.Default"/> and project through <c>ToEmitterOptions</c>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmitterOptionsDefaultsAndProjectionRoundTrip()
    {
        var defaults = CSharpApiGeneratorOptions.FromManifest(RepositoryDirectory, CacheDirectory);
        await Assert.That(defaults.Layout).IsEqualTo(ZensicalPageLayout.MemberPages);
        await Assert.That(defaults.InlineMemberStyle).IsEqualTo(ZensicalInlineMemberStyle.Expanded);
        await Assert.That(defaults.MinimumMembersForSeparatePages).IsEqualTo(0);
        await Assert.That(defaults.MaxPages).IsNull();
        await Assert.That(defaults.ExcludeObsolete).IsFalse();
        await Assert.That(defaults.IncludeHierarchyDiagrams).IsTrue();
        await Assert.That(defaults.IncludeInSearch).IsTrue();
        await Assert.That(defaults.MicrosoftLearnBaseUrl).IsEqualTo(CSharpApiGeneratorOptions.DefaultMicrosoftLearnBaseUrl);
        await Assert.That(defaults.PackageRouting).IsEmpty();

        PackageRoutingRule[] routing = [new("Core", "MyLib")];
        var configured = defaults with
        {
            Layout = ZensicalPageLayout.MemberKindPages,
            InlineMemberStyle = ZensicalInlineMemberStyle.Collapsible,
            MinimumMembersForSeparatePages = ConfiguredMemberThreshold,
            MaxPages = ConfiguredPageBudget,
            ExcludeObsolete = true,
            IncludeHierarchyDiagrams = false,
            IncludeInSearch = false,
            MicrosoftLearnBaseUrl = "https://docs.example.test/api/",
            PackageRouting = routing,
        };
        configured.Validate();
        var projected = configured.ToEmitterOptions();

        await Assert.That(projected.Layout).IsEqualTo(ZensicalPageLayout.MemberKindPages);
        await Assert.That(projected.InlineMemberStyle).IsEqualTo(ZensicalInlineMemberStyle.Collapsible);
        await Assert.That(projected.MinimumMembersForSeparatePages).IsEqualTo(ConfiguredMemberThreshold);
        await Assert.That(projected.MaxPages).IsEqualTo(ConfiguredPageBudget);
        await Assert.That(projected.ExcludeObsolete).IsTrue();
        await Assert.That(projected.IncludeHierarchyDiagrams).IsFalse();
        await Assert.That(projected.IncludeInSearch).IsFalse();
        await Assert.That(projected.MicrosoftLearnBaseUrl).IsEqualTo("https://docs.example.test/api/");
        await Assert.That(projected.PackageRouting).IsSameReferenceAs(routing);
    }

    /// <summary><c>Validate</c> rejects out-of-range emitter layout, style, threshold, budget, URL, and routing values.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ValidateRejectsInvalidEmitterSettings()
    {
        var valid = CSharpApiGeneratorOptions.FromManifest(RepositoryDirectory, CacheDirectory);

        await Assert.That(() => (valid with { Layout = (ZensicalPageLayout)(-1) }).Validate())
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => (valid with { Layout = UnknownLayout }).Validate())
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => (valid with { InlineMemberStyle = (ZensicalInlineMemberStyle)(-1) }).Validate())
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => (valid with { InlineMemberStyle = UnknownInlineStyle }).Validate())
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => (valid with { MinimumMembersForSeparatePages = -1 }).Validate())
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => (valid with { MaxPages = 0 }).Validate())
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => (valid with { MaxPages = NegativePageBudget }).Validate())
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => (valid with { MicrosoftLearnBaseUrl = string.Empty }).Validate())
            .Throws<ArgumentException>();
        await Assert.That(() => (valid with { PackageRouting = null! }).Validate())
            .Throws<ArgumentNullException>();
        await Assert.That(() => (valid with { PackageRouting = [new(string.Empty, "MyLib")] }).Validate())
            .Throws<ArgumentException>();
        await Assert.That(() => (valid with { PackageRouting = [new("Core", "  ")] }).Validate())
            .Throws<ArgumentException>();
    }
}
