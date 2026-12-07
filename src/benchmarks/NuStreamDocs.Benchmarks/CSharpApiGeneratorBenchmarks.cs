// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NuStreamDocs.CSharpApiGenerator;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using SourceDocParser;
using SourceDocParser.Model;
using ApiGenerator = NuStreamDocs.CSharpApiGenerator.CSharpApiGenerator;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures extracting an API catalog and generating Markdown from a documented local assembly.</summary>
[DebuggerDisplay("CSharpApiGeneratorBenchmarks: SensorCount={SensorCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class CSharpApiGeneratorBenchmarks
{
    /// <summary>Public sensor classes in the small fixture.</summary>
    private const int SmallAssembly = 8;

    /// <summary>Public sensor classes in the larger fixture.</summary>
    private const int LargeAssembly = 128;

    /// <summary>The interface and enum shared by the generated classes.</summary>
    private const int SharedTypeCount = 2;

    /// <summary>Setup time limit in minutes.</summary>
    private const int SetupTimeoutMinutes = 2;

    /// <summary>Discards Markdown after the real sink encodes each generated page.</summary>
    private readonly CallbackPageSink _discard = new(static (_, _) => { });

    /// <summary>Directory containing the assembly and XML documentation.</summary>
    private DirectoryPath _fixture;

    /// <summary>Options pointing at the compiled fixture.</summary>
    private CSharpApiGeneratorOptions _options = null!;

    /// <summary>Gets or sets the number of sensor classes in the fixture assembly.</summary>
    [Params(SmallAssembly, LargeAssembly)]
    public int SensorCount { get; set; }

    /// <summary>Compiles an offline fixture and checks the API catalog and generated Markdown.</summary>
    /// <returns>A task representing fixture setup.</returns>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _fixture = Directory.CreateTempSubdirectory("nustreamdocs-api-benchmark-").FullName;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(SetupTimeoutMinutes));
            DirectoryPath runtime = new(RuntimeEnvironment.GetRuntimeDirectory());
            var assembly = _fixture.File("SensorLibrary.dll");
            CompileFixture(assembly, runtime, SensorCount, timeout.Token);
            ApiCompatString tfm = StringCompose.ConcatInt("net", Environment.Version.Major, ".0");
            _options = CSharpApiGeneratorOptions.From(new LocalAssembliesInput(tfm, [assembly], [runtime]));
            await VerifyOutputsAsync(_options, SensorCount, timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    /// <summary>Deletes the compiled fixture.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _fixture.DeleteRecursive(true);

    /// <summary>Extracts the local assembly into an in-memory API catalog.</summary>
    /// <returns>The extracted catalog.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<DirectExtractionResult> Extract() => ApiGenerator.ExtractAsync(_options, null, CancellationToken.None);

    /// <summary>Generates UTF-8 Markdown pages for the local assembly.</summary>
    /// <returns>The generation summary.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<ExtractionResult> Generate() => ApiGenerator.GenerateAsync(_options, _discard, null, CancellationToken.None);

    /// <summary>Discovers API pages through the plugin and drains the synthetic page stream.</summary>
    /// <returns>The number of synthetic pages, including the API index.</returns>
    [Benchmark]
    public async Task<int> DiscoverAndDrain()
    {
        var cancellationToken = CancellationToken.None;
        var plugin = new CSharpApiGeneratorPlugin(_options);
        var context = new BuildDiscoverContext(_fixture, _fixture, [], new());
        await plugin.DiscoverAsync(context, cancellationToken).ConfigureAwait(false);

        var count = 0;
        await foreach (var page in context.SyntheticPages.DrainAsync(cancellationToken).ConfigureAwait(false))
        {
            _ = page;
            count++;
        }

        return count;
    }

    /// <summary>Builds the fixture and its XML docs without a PDB or SourceLink record.</summary>
    /// <param name="assembly">Assembly output path.</param>
    /// <param name="runtime">Local runtime directory containing the core reference.</param>
    /// <param name="sensorCount">Number of public sensor classes.</param>
    /// <param name="cancellationToken">Token that cancels compilation.</param>
    /// <exception cref="InvalidDataException">The fixture could not be compiled.</exception>
    private static void CompileFixture(FilePath assembly, DirectoryPath runtime, int sensorCount, CancellationToken cancellationToken)
    {
        var syntax = CSharpSyntaxTree.ParseText(BuildSource(sensorCount), cancellationToken: cancellationToken);
        var coreLibrary = MetadataReference.CreateFromFile(runtime.File("System.Private.CoreLib.dll"));
        var compilation = CSharpCompilation.Create("SensorLibrary", [syntax], [coreLibrary], new(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
        using var assemblyStream = File.Create(assembly);
        using var documentationStream = File.Create(assembly.WithExtension(".xml"));
        var result = compilation.Emit(assemblyStream, xmlDocumentationStream: documentationStream, cancellationToken: cancellationToken);
        if (!result.Success)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, result.Diagnostics));
        }
    }

    /// <summary>Creates the source for a documented sensor library.</summary>
    /// <param name="sensorCount">Number of public sensor classes.</param>
    /// <returns>C# compilation input.</returns>
    private static ApiCompatString BuildSource(int sensorCount)
    {
        var source = new StringBuilder("""
            namespace SensorLibrary;

            /// <summary>Reads values from a sensor.</summary>
            public interface ISensor<T>
            {
                /// <summary>Reads the active sensor value.</summary>
                T Read();
            }

            /// <summary>Indicates how the sensor is operating.</summary>
            public enum SensorState { Inactive, Active }

            """);
        for (var i = 0; i < sensorCount; i++)
        {
            _ = source.AppendLine()
                .AppendLine("/// <summary>Measures a numbered sensor channel.</summary>")
                .Append("public sealed class Sensor").Append(i).AppendLine(" : ISensor<int>")
                .AppendLine("""
                    {
                        /// <summary>Gets the current operating state.</summary>
                        public SensorState State { get; private set; }

                        /// <summary>Reads the active sensor value.</summary>
                        public int Read() => Read(1);

                        /// <summary>Scales the current reading.</summary>
                        /// <param name="scale">Multiplier applied to the raw reading.</param>
                        /// <returns>The scaled reading.</returns>
                        public int Read(int scale) => 42 * scale;

                        /// <summary>Starts collecting values.</summary>
                        public void Start() => State = SensorState.Active;
                    }
                    """);
        }

        return source.ToString();
    }

    /// <summary>Checks type counts, source-link absence, and the final sensor's documentation.</summary>
    /// <param name="options">Options for the compiled local assembly.</param>
    /// <param name="sensorCount">Number of public sensor classes.</param>
    /// <param name="cancellationToken">Token that cancels verification.</param>
    /// <returns>A task representing the output checks.</returns>
    /// <exception cref="InvalidDataException">The catalog or Markdown differs from the expected reference.</exception>
    private static async Task VerifyOutputsAsync(CSharpApiGeneratorOptions options, int sensorCount, CancellationToken cancellationToken)
    {
        var expectedCount = sensorCount + SharedTypeCount;
        ApiCompatString finalType = StringCompose.ConcatInt("SensorLibrary.Sensor", sensorCount - 1);
        var catalog = await ApiGenerator.ExtractAsync(options, null, cancellationToken).ConfigureAwait(false);
        var foundType = false;
        for (var i = 0; i < catalog.CanonicalTypes.Length; i++)
        {
            foundType |= string.Equals(catalog.CanonicalTypes[i].FullName, finalType, StringComparison.Ordinal);
        }

        if (catalog.LoadFailures is not 0 || catalog.CanonicalTypes.Length != expectedCount || !foundType || catalog.SourceLinks is [_, ..])
        {
            throw new InvalidDataException("Local assembly extraction did not produce the expected offline catalog.");
        }

        ConcurrentDictionary<FilePath, byte[]> pages = new();
        var generated = await ApiGenerator.GenerateAsync(options, new CallbackPageSink((path, bytes) => pages[path] = bytes), null, cancellationToken)
            .ConfigureAwait(false);
        if (generated.LoadFailures is not 0 || generated.CanonicalTypes != expectedCount || generated.PagesEmitted < expectedCount || !HasFinalSensor(pages, finalType))
        {
            throw new InvalidDataException("Local assembly generation did not produce the expected API Markdown.");
        }
    }

    /// <summary>Checks for the Markdown page naming and documenting the final generated sensor.</summary>
    /// <param name="pages">Generated Markdown pages by output path.</param>
    /// <param name="finalType">Fully qualified type name of the final sensor.</param>
    /// <returns>True when the final sensor is documented.</returns>
    private static bool HasFinalSensor(ConcurrentDictionary<FilePath, byte[]> pages, ApiCompatString finalType)
    {
        var expectedType = Encoding.UTF8.GetBytes(finalType);
        foreach (var (_, page) in pages)
        {
            if (page.AsSpan().IndexOf(expectedType) >= 0 && page.AsSpan().IndexOf("Measures a numbered sensor channel."u8) >= 0)
            {
                return true;
            }
        }

        return false;
    }
}
