// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Checks the public record contracts used by CSharpApiGenerator.</summary>
public class CSharpApiGeneratorRecordContractTests
{
    /// <summary>Maximum generated input length.</summary>
    private const int MaximumLength = 32;

    /// <summary>Generated cases for each model.</summary>
    private const int Samples = 64;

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
                    var options = CSharpApiGeneratorOptions.From(copy);
                    options.Validate();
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
                        && ReferenceEquals(options.Inputs[0], copy);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
}
