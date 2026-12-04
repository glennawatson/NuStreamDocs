// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.CSharpApiGenerator;

/// <summary>
/// Discriminated input source for <see cref="CSharpApiGeneratorOptions"/>. One of
/// <see cref="NuGetManifestInput"/>, <see cref="NuGetPackagesInput"/>,
/// <see cref="LocalAssembliesInput"/>, or <see cref="CustomInput"/>.
/// </summary>
public abstract record CSharpApiGeneratorInput
{
    /// <summary>Initializes a new instance of the <see cref="CSharpApiGeneratorInput"/> class.</summary>
    private protected CSharpApiGeneratorInput()
    {
    }

    /// <summary>Returns the error for an input that the generator does not support.</summary>
    /// <param name="input">Unsupported input instance.</param>
    /// <returns>The error identifying the input type.</returns>
    internal static ArgumentException CreateUnknownInputException(CSharpApiGeneratorInput input)
    {
        // An input instance has a closed named runtime type, not an open generic type or a function pointer.
        return new(StringCompose.Concat("Unknown input shape: ", input.GetType().FullName!), nameof(input));
    }
}
