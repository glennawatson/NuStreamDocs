// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Common;
using SourceDocParser.Zensical.Options;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Checks the public record contracts used by CSharpApiGenerator.</summary>
public class CSharpApiGeneratorRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

    /// <summary>Member threshold used in the contract check.</summary>
    private const int MemberThreshold = 2;

    /// <summary>Page budget used in the contract check.</summary>
    private const int PageBudget = 250;

    /// <summary>The public base copy preserves each acquisition strategy and its payload through options creation and validation.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InputStrategyCopiesKeepTheirConcreteTypeAndSources() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, local, manifest) = sample;
                    const string Framework = "net11.0";
                    var package = new NuGetPackageReference(label, "1.0.0");
                    var (id, version) = package;
                    var source = new LocalAssemblySource(Framework, [new FilePath(label)], []);
                    CSharpApiGeneratorInput input = (local, manifest) switch
                    {
                        (true, true) => new CustomInput(source),
                        (true, false) => new LocalAssembliesInput(Framework, [new FilePath(label)]),
                        (false, true) => new NuGetManifestInput(label, "cache"),
                        _ => new NuGetPackagesInput([package], "cache", [Framework])
                    };
                    var copy = input with { };
                    var options = CSharpApiGeneratorOptions.From(copy) with
                    {
                        Layout = local ? ZensicalPageLayout.TypePages : ZensicalPageLayout.MemberPages,
                        InlineMemberStyle = manifest ? ZensicalInlineMemberStyle.Collapsible : ZensicalInlineMemberStyle.Expanded,
                        MinimumMembersForSeparatePages = local ? MemberThreshold : 0,
                        MaxPages = manifest ? PageBudget : null,
                        ExcludeObsolete = local,
                        IncludeHierarchyDiagrams = !local,
                        IncludeInSearch = !manifest,
                        MicrosoftLearnBaseUrl = $"https://learn.example.test/{label}/",
                        PackageRouting = [new(label, label)],
                    };
                    var optionsCopy = options with { };
                    optionsCopy.Validate();
                    var contentsMatch = copy switch
                    {
                        CustomInput custom => ReferenceEquals(custom.Source, source),
                        LocalAssembliesInput assemblies => assemblies.AssemblyPaths[0].Value == label
                            && ReferenceEquals(assemblies.AssemblyPaths, ((LocalAssembliesInput)input).AssemblyPaths),
                        NuGetManifestInput lookup => lookup.RootDirectory.Value == label,
                        NuGetPackagesInput packages => packages.Packages[0] == package
                            && ReferenceEquals(packages.Packages, ((NuGetPackagesInput)input).Packages),
                        _ => false
                    };
                    return id == label && version == package.Version && contentsMatch && copy == input
                        && !ReferenceEquals(copy, input) && copy.GetHashCode() == input.GetHashCode()
                        && optionsCopy == options && !ReferenceEquals(optionsCopy, options)
                        && optionsCopy.GetHashCode() == options.GetHashCode()
                        && ReferenceEquals(optionsCopy.Inputs[0], copy);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
