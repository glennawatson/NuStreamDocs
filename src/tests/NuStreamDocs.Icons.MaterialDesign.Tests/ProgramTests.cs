// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using NuStreamDocs.Icons.MaterialDesign.Regen;

namespace NuStreamDocs.Icons.MaterialDesign.Tests;

/// <summary>Offline icon generator command and source emission tests.</summary>
public class ProgramTests
{
    /// <summary>Expected status when the checkout lacks its SVG directory.</summary>
    private const int MissingSvgDirectoryExitCode = 1;

    /// <summary>External process failure used for diagnostic assertions.</summary>
    private const int FailureExitCode = 128;

    /// <summary>Default catalogue source file name.</summary>
    private const string CatalogueFileName = "MdiIconData.g.cs";

    /// <summary>The public CLI rejects a null argument array before cloning.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Main_NullArguments_Throws() =>
        await Assert.That(static () => Program.Main(null!)).Throws<ArgumentNullException>();

    /// <summary>The command accepts both output flag forms and emits a stable catalog.</summary>
    /// <param name="flag">Output option spelling.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("--output")]
    [Arguments("-o")]
    public async Task RunAsync_LocalIcons_GeneratesIndexedPaths(string flag)
    {
        using var root = new TemporaryRepository();
        await using StringWriter diagnostics = new(CultureInfo.InvariantCulture);
        await using StringWriter output = new(CultureInfo.InvariantCulture);
        var catalog = Path.Combine(root.Path, "generated", CatalogueFileName);
        var result = await Program.RunAsync(["ignored", flag, catalog], root.Path, output, diagnostics, WriteSvgFixturesAsync, CancellationToken.None);

        var source = await File.ReadAllTextAsync(catalog, CancellationToken.None);
        await Assert.That(result).IsEqualTo(0);
        await Assert.That(source).Contains("internal const int Count = 4;");
        await Assert.That(source).Contains("internal const int MaxNameLength = 6;");
        await Assert.That(source).Contains("(\"ale\"u8 +\n        \"ape\"u8 +");
        await Assert.That(source).Contains("(\"M0 1Z\"u8 +\n        \"M1 2Z\"u8 +");
        await Assert.That(source).Contains("0, 5, 10, 15, 20,");
        await Assert.That(diagnostics.ToString()).Contains("2 icon(s) skipped");
        await Assert.That(output.ToString()).Contains("Done.");
    }

    /// <summary>The default path uses the icon project's generated file name.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RunAsync_DefaultPath_WritesEmptyCatalogToDefaultLocation()
    {
        using var root = new TemporaryRepository();
        var result = await Program.RunAsync([], root.Path, TextWriter.Null, TextWriter.Null, CreateEmptySvgDirectoryAsync, CancellationToken.None);
        var catalog = Path.Combine(root.Path, "src", "NuStreamDocs.Icons.MaterialDesign", CatalogueFileName);

        await Assert.That(result).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(catalog, CancellationToken.None)).Contains("internal const int Count = 0;");
    }

    /// <summary>A malformed UTF-8 path cannot replace the last complete catalogue.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task WriteAsync_InvalidPathBytes_PreservesOutput(CancellationToken cancellationToken)
    {
        using var root = new TemporaryRepository();
        var catalogue = Path.Combine(root.Path, CatalogueFileName);
        await File.WriteAllTextAsync(catalogue, "original", cancellationToken);
        await Assert.That(() => MdiCatalogueWriter.WriteAsync(catalogue, [("icon", [byte.MaxValue])], cancellationToken))
            .Throws<DecoderFallbackException>();
        await Assert.That(await File.ReadAllTextAsync(catalogue, cancellationToken)).IsEqualTo("original");
        await Assert.That(Directory.GetFiles(root.Path)).Count().IsEqualTo(1);
    }

    /// <summary>Output validation rejects an outside path or a non-source extension before cloning.</summary>
    /// <param name="outside">Whether to target a sibling of the repository.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RunAsync_InvalidPath_DoesNotClone(bool outside)
    {
        using var root = new TemporaryRepository();
        var path = outside ? Path.Combine(root.Path, "..", "outside-catalog.g.cs") : Path.Combine(root.Path, "catalog.txt");

        await Assert.That(() => Program.RunAsync(["--output", path], root.Path, TextWriter.Null, TextWriter.Null, UnexpectedCloneAsync, CancellationToken.None))
            .Throws<ArgumentException>();
    }

    /// <summary>A missing SVG directory reports a failure and leaves the output untouched.</summary>
    /// <param name="checkoutRemoved">Whether the clone process removed its temporary directory.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RunAsync_NoSvgDirectory_ReturnsFailure(bool checkoutRemoved)
    {
        using var root = new TemporaryRepository();
        await using StringWriter diagnostics = new(CultureInfo.InvariantCulture);
        var catalog = Path.Combine(root.Path, "catalog.g.cs");
        var result = await Program.RunAsync(
            ["--output", catalog],
            root.Path,
            TextWriter.Null,
            diagnostics,
            checkoutRemoved ? RemoveCheckoutAsync : EmptyCloneAsync,
            CancellationToken.None);

        await Assert.That(result).IsEqualTo(MissingSvgDirectoryExitCode);
        await Assert.That(File.Exists(catalog)).IsFalse();
        await Assert.That(diagnostics.ToString()).Contains("clone did not produce");
        await Assert.That(diagnostics.ToString().Contains("temp dir not fully deleted", StringComparison.Ordinal)).IsEqualTo(checkoutRemoved);
    }

    /// <summary>Cancellation prevents starting a clone or writing any output.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RunAsync_AlreadyCanceled_DoesNotClone()
    {
        using var root = new TemporaryRepository();
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        await Assert.That(() => Program.RunAsync([], root.Path, TextWriter.Null, TextWriter.Null, UnexpectedCloneAsync, cancellation.Token))
            .Throws<OperationCanceledException>();
    }

    /// <summary>A failed clone does not leave its temporary checkout behind.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RunAsync_CloneFailed_RemovesCheckoutAndRethrows()
    {
        using var root = new TemporaryRepository();
        string? checkout = null;
        var result = await Assert.That(() => Program.RunAsync(
            [],
            root.Path,
            TextWriter.Null,
            TextWriter.Null,
            (info, _) =>
            {
                checkout = info.ArgumentList[^1];
                return Task.FromException(new IOException("Local checkout failed."));
            },
            CancellationToken.None)).Throws<IOException>();

        await Assert.That(result!.Message).IsEqualTo("Local checkout failed.");
        await Assert.That(checkout).IsNotNull();
        await Assert.That(Directory.Exists(checkout)).IsFalse();
    }

    /// <summary>Both redirected streams are drained and a successful child exits without error.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RunCloneProcessAsync_Success_Completes()
    {
        await Program.RunCloneProcessAsync(CreateOfflineProcess("--version"), CancellationToken.None);
        await Assert.That(static () => Program.CheckCloneExit(0, null, default)).ThrowsNothing();
    }

    /// <summary>A nonzero child exit preserves the failure diagnostic.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RunCloneProcessAsync_NonzeroExit_Throws()
    {
        var error = await Assert.That(static () => Program.RunCloneProcessAsync(CreateOfflineProcess("--not-a-regen-option"), CancellationToken.None))
            .Throws<InvalidOperationException>();

        await Assert.That(error!.Message).Contains("git clone exited");
    }

    /// <summary>A reported signal takes precedence over the numeric exit status.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CheckCloneExit_Signal_PreservesSignalAndError()
    {
        var error = await Assert.That(static () => Program.CheckCloneExit(FailureExitCode, PosixSignal.SIGTERM, "interrupted")).Throws<InvalidOperationException>();

        await Assert.That(error!.Message).IsEqualTo("git clone terminated by signal SIGTERM: interrupted");
    }

    /// <summary>Quotes, backslashes, and controls are emitted as C# literal escapes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AppendUtf8Literal_EscapesSourceCharacters()
    {
        StringBuilder output = new();
        MdiCatalogueWriter.AppendUtf8Literal(output, "a\"\\\n\r\t\0\u007Fé"u8);

        await Assert.That(output.ToString()).IsEqualTo("\"a\\\"\\\\\\u000A\\u000D\\u0009\\u0000\\u007Fé\"u8");
    }

    /// <summary>Creates an offline process independent of the shell and Git.</summary>
    /// <param name="argument">Argument passed to the local .NET host.</param>
    /// <returns>Process configuration for the test.</returns>
    private static ProcessStartInfo CreateOfflineProcess(string argument) =>
        new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        { ArgumentList = { argument }, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };

    /// <summary>Populates the clone's expected directory with valid and invalid local SVGs.</summary>
    /// <param name="info">The clone command and target directory.</param>
    /// <param name="cancellationToken">Cancellation for writing fixtures.</param>
    /// <returns>Async fixture setup.</returns>
    private static async Task WriteSvgFixturesAsync(ProcessStartInfo info, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(info.ArgumentList[^1], "svg");
        _ = Directory.CreateDirectory(directory);
        (string File, string Content)[] fixtures =
        [
            ("arrows.svg", "<svg><path d=\"M2 4Z\"/></svg>"),
            ("ape.svg", "<svg><path d=\"M1 2Z\"/></svg>"),
            ("ale.svg", "<svg><path d=\"M0 1Z\"/></svg>"),
            ("bat.svg", "<svg><path d=\"M2 1Z\"/></svg>"),
            ("bad.svg", "<svg><line/></svg>"),
            ("open.svg", "<svg><path d=\"not terminated"),
        ];
        for (var i = 0; i < fixtures.Length; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, fixtures[i].File), fixtures[i].Content, cancellationToken);
        }
    }

    /// <summary>Creates a valid empty checkout.</summary>
    /// <param name="info">Command containing the target directory.</param>
    /// <param name="cancellationToken">Cancellation for the fake checkout.</param>
    /// <returns>A completed operation.</returns>
    private static Task CreateEmptySvgDirectoryAsync(ProcessStartInfo info, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = Directory.CreateDirectory(Path.Combine(info.ArgumentList[^1], "svg"));
        return Task.CompletedTask;
    }

    /// <summary>Finishes without creating the expected SVG subdirectory.</summary>
    /// <param name="info">Command containing the target directory.</param>
    /// <param name="cancellationToken">Cancellation for the fake checkout.</param>
    /// <returns>A completed operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task EmptyCloneAsync(ProcessStartInfo info, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Simulates a failed checkout that removes its temporary directory.</summary>
    /// <param name="info">Command containing the target directory.</param>
    /// <param name="cancellationToken">Cancellation for the fake checkout.</param>
    /// <returns>A completed operation.</returns>
    private static Task RemoveCheckoutAsync(ProcessStartInfo info, CancellationToken cancellationToken)
    {
        Directory.Delete(info.ArgumentList[^1]);
        return Task.CompletedTask;
    }

    /// <summary>Fails if argument checking or cancellation unexpectedly starts a checkout.</summary>
    /// <param name="info">Unexpected command settings.</param>
    /// <param name="cancellationToken">Cancellation for the fake checkout.</param>
    /// <returns>A failed operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task UnexpectedCloneAsync(ProcessStartInfo info, CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException("The clone process should not start."));

    /// <summary>Owns each test's generated output and removes it at the end.</summary>
    private sealed class TemporaryRepository : IDisposable
    {
        /// <summary>Gets the scratch repository root.</summary>
        public string Path { get; } = Directory.CreateTempSubdirectory("mdi-regen-tests-").FullName;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => Directory.Delete(Path, true);
    }
}
