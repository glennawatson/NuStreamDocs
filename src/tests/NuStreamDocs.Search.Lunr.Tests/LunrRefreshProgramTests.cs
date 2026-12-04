// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using CsCheck;
using NuStreamDocs.Common;
using RefreshProgram = NuStreamDocs.Search.Lunr.Refresh.Program;

namespace NuStreamDocs.Search.Lunr.Tests;

/// <summary>Exercises the Lunr asset refresh command without a network connection.</summary>
public class LunrRefreshProgramTests
{
    /// <summary>Name of the asset managed by the command.</summary>
    private const string AssetFileName = "lunr.min.js";

    /// <summary>Flag that selects an output path.</summary>
    private const string OutputFlag = "--output";

    /// <summary>Flag that selects the upstream release.</summary>
    private const string VersionFlag = "--version";

    /// <summary>A small JavaScript response served by the in-memory transport.</summary>
    private static readonly byte[] Asset = [.. "var lunr = {};\n"u8];

    /// <summary>Both help options print the usage without creating a transport.</summary>
    /// <param name="flag">Help option supplied to the command.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("--help")]
    [Arguments("-h")]
    public async Task RunAsync_Help_PrintsUsageWithoutRequest(string flag, CancellationToken cancellationToken)
    {
        using RefreshFixture fixture = new();
        var exitCode = await fixture.RunAsync([flag], cancellationToken);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(fixture.Output).Contains("Downloads lunr.min.js from jsDelivr");
        await Assert.That(fixture.RequestUri).IsNull();
    }

    /// <summary>The executable help path runs independently of any repository layout.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Main_Help_ReturnsSuccess() =>
        await Assert.That(await RefreshProgram.Main(["--help"])).IsEqualTo(0);

    /// <summary>Unsafe or empty release values fail before the command calls HTTP.</summary>
    /// <param name="version">Invalid release value.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(".hidden")]
    [Arguments("2.3/9")]
    public async Task RunAsync_InvalidVersion_RejectsBeforeRequest(string version, CancellationToken cancellationToken)
    {
        using RefreshFixture fixture = new();
        var exitCode = await fixture.RunAsync([VersionFlag, version], cancellationToken);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Errors).Contains("must hold only letters, digits");
        await Assert.That(fixture.RequestUri).IsNull();
    }

    /// <summary>Paths outside the source root and paths with another extension are rejected.</summary>
    /// <param name="outsideSource">Whether the destination is a sibling of the source root.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RunAsync_InvalidOutput_RejectsBeforeRequest(bool outsideSource, CancellationToken cancellationToken)
    {
        using RefreshFixture fixture = new();
        var target = outsideSource ? (fixture.Root / "src-other").File(AssetFileName) : fixture.Source.File("lunr.txt");
        var exitCode = await fixture.RunAsync([OutputFlag, target.Value], cancellationToken);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Errors).Contains("must be a '.js' file under");
        await Assert.That(fixture.RequestUri).IsNull();
        await Assert.That(target.Exists()).IsFalse();
    }

    /// <summary>Default arguments download the pinned asset to the package's asset directory.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_DefaultOptions_WritesAssetAndReportsHash(CancellationToken cancellationToken)
    {
        using RefreshFixture fixture = new();
        var target = (fixture.Source / "NuStreamDocs.Search.Lunr" / "Assets").File(AssetFileName);
        var exitCode = await fixture.RunAsync([], cancellationToken);
        var actual = await File.ReadAllBytesAsync(target, cancellationToken);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(fixture.RequestUri?.AbsoluteUri).IsEqualTo("https://cdn.jsdelivr.net/npm/lunr@2.3.9/lunr.min.js");
        await Assert.That(fixture.UserAgent).IsEqualTo("NuStreamDocs.Search.Lunr.Refresh/1.0");
        await Assert.That(actual.AsSpan().SequenceEqual(Asset)).IsTrue();
        await Assert.That(fixture.Output).Contains($"SHA-256: {Convert.ToHexStringLower(SHA256.HashData(Asset))}");
    }

    /// <summary>An explicit prerelease and an uppercase JavaScript extension select the requested asset and output.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_ExplicitOptions_UseRequestedReleaseAndDestination(CancellationToken cancellationToken)
    {
        using RefreshFixture fixture = new();
        var target = (fixture.Source / "alternate").File("lunr.JS");
        var exitCode = await fixture.RunAsync([VersionFlag, "3.0.0-beta.1", OutputFlag, target.Value], cancellationToken);
        var actual = await File.ReadAllBytesAsync(target, cancellationToken);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(fixture.RequestUri?.AbsoluteUri).Contains("lunr@3.0.0-beta.1/");
        await Assert.That(actual.AsSpan().SequenceEqual(Asset)).IsTrue();
    }

    /// <summary>A failed HTTP request leaves an existing asset untouched.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_FailedHttpResponse_PreservesExistingFile(CancellationToken cancellationToken)
    {
        using RefreshFixture fixture = new() { Status = HttpStatusCode.ServiceUnavailable };
        var target = fixture.Source.File(AssetFileName);
        const string ExistingAsset = "old contents";
        await File.WriteAllTextAsync(target, ExistingAsset, cancellationToken);

        var exitCode = await fixture.RunAsync([OutputFlag, target.Value], cancellationToken);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Errors).Contains("503");
        await Assert.That(await File.ReadAllTextAsync(target, cancellationToken)).IsEqualTo(ExistingAsset);
    }

    /// <summary>A response split into many chunks still replaces the old asset and reports the digest of every byte.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_GeneratedChunkedResponses_ReplacesAssetAndHashesAllBytes(CancellationToken cancellationToken)
    {
        const int BoundaryCrossingBytes = (64 * 1024) + 7;
        const int LargestGeneratedPayload = 96 * 1024;
        await Assert.That(await AssetMatchesResponseAsync(0, 0, cancellationToken)).IsTrue();
        await Assert.That(await AssetMatchesResponseAsync(BoundaryCrossingBytes, 0, cancellationToken)).IsTrue();
        await Gen.Select(Gen.Int[0, LargestGeneratedPayload], Gen.Byte).SampleAsync(
            sample => AssetMatchesResponseAsync(sample.Item1, sample.Item2, cancellationToken),
            iter: 32,
            threads: 1);
    }

    /// <summary>A transport failure or cancellation after receiving data leaves the previous asset intact.</summary>
    /// <param name="cancel">Whether to cancel the download rather than throw an I/O error.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RunAsync_BodyInterrupted_PreservesAssetAndRemovesPartialFile(bool cancel, CancellationToken cancellationToken)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using ChunkedBody body = new(Asset) { InterruptedRead = cancel ? caller.Cancel : static () => throw new IOException("Broken response body.") };
        using RefreshFixture fixture = new() { ResponseBody = body };
        var target = fixture.Source.File(AssetFileName);
        const string ExistingAsset = "old contents";
        await File.WriteAllTextAsync(target, ExistingAsset, cancellationToken);

        if (cancel)
        {
            await Assert.That(async () => await fixture.RunAsync([OutputFlag, target.Value], caller.Token))
                .Throws<OperationCanceledException>();
        }
        else
        {
            var exitCode = await fixture.RunAsync([OutputFlag, target.Value], caller.Token);
            await Assert.That(exitCode).IsEqualTo(1);
        }

        await Assert.That(body.CompletedReads).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(target, cancellationToken)).IsEqualTo(ExistingAsset);
        await Assert.That(Directory.GetFiles(fixture.Source).AsSpan().SequenceEqual([target.Value])).IsTrue();
        await Assert.That(fixture.Output).DoesNotContain("SHA-256");
    }

    /// <summary>A file blocking the output directory produces an I/O error and no asset write.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_OutDirIsAFile_ReturnsIoError(CancellationToken cancellationToken)
    {
        using RefreshFixture fixture = new();
        const string Blocker = "blocker";
        var blockerPath = fixture.Source.File(Blocker);
        var target = (fixture.Source / Blocker).File(AssetFileName);
        await File.WriteAllBytesAsync(blockerPath, Asset, cancellationToken);

        var exitCode = await fixture.RunAsync([OutputFlag, target.Value], cancellationToken);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Errors).Contains("error:");
        await Assert.That(target.Exists()).IsFalse();
    }

    /// <summary>Errors outside the expected file and request failures propagate to the caller.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_UnexpectedTransportError_Propagates(CancellationToken cancellationToken)
    {
        using RefreshFixture fixture = new() { RequestError = new InvalidOperationException("Broken transport.") };

        await Assert.That(async () => await fixture.RunAsync([], cancellationToken)).Throws<InvalidOperationException>();
    }

    /// <summary>The source search stops at the filesystem root or its maximum depth.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindSrcRoot_NoMatchingFolder_StopsAtBounds()
    {
        const int LevelsBelowRoot = 9;
        using RefreshFixture fixture = new();
        var platformRoot = Path.GetPathRoot(fixture.Root.Value);
        var nested = fixture.Root;
        for (var i = 0; i < LevelsBelowRoot; i++)
        {
            nested /= "nested";
        }

        await Assert.That(RefreshProgram.FindSrcRoot(platformRoot).Value).IsEqualTo(platformRoot);
        await Assert.That(RefreshProgram.FindSrcRoot(nested)).IsEqualTo(fixture.Root / "nested");
    }

    /// <summary>The real transport retains its compression and certificate settings without making a request.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CreateHandler_ConfiguresCdnTransport()
    {
        using var handler = RefreshProgram.CreateHandler();
        var client = RefreshProgram.GetDefaultClient();

        await Assert.That(handler.AutomaticDecompression).IsEqualTo(DecompressionMethods.All);
        await Assert.That(handler.CheckCertificateRevocationList).IsTrue();
        await Assert.That(RefreshProgram.GetDefaultClient()).IsSameReferenceAs(client);
    }

    /// <summary>Checks that a chunked response replaces the asset, reports the expected hash, and leaves no extra file.</summary>
    /// <param name="length">Number of response bytes.</param>
    /// <param name="marker">Offset in the generated byte pattern.</param>
    /// <param name="cancellationToken">Cancellation for fixture I/O and the command.</param>
    /// <returns>Whether the command preserved the response and reported its digest.</returns>
    private static async Task<bool> AssetMatchesResponseAsync(int length, byte marker, CancellationToken cancellationToken)
    {
        var payload = new byte[length];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i + marker);
        }

        await using ChunkedBody body = new(payload);
        using RefreshFixture fixture = new() { ResponseBody = body };
        var target = fixture.Source.File(AssetFileName);
        await File.WriteAllBytesAsync(target, Asset, cancellationToken);

        var exitCode = await fixture.RunAsync([OutputFlag, target.Value], cancellationToken);
        var actual = await File.ReadAllBytesAsync(target, cancellationToken);
        var hash = Convert.ToHexStringLower(SHA256.HashData(payload));
        return exitCode is 0 && actual.AsSpan().SequenceEqual(payload)
            && fixture.Output.Contains($"SHA-256: {hash}", StringComparison.Ordinal)
            && Directory.GetFiles(fixture.Source).AsSpan().SequenceEqual([target.Value]);
    }

    /// <summary>A private source root and transport for one command invocation.</summary>
    private sealed class RefreshFixture : IDisposable
    {
        /// <summary>Collects progress and usage output.</summary>
        private readonly StringWriter _output = new(CultureInfo.InvariantCulture);

        /// <summary>Collects command errors.</summary>
        private readonly StringWriter _errors = new(CultureInfo.InvariantCulture);

        /// <summary>Client owned by this fixture.</summary>
        private HttpClient? _client;

        /// <summary>Initializes a new instance of the <see cref="RefreshFixture"/> class.</summary>
        public RefreshFixture()
        {
            Root = Directory.CreateTempSubdirectory("lunr-refresh-").FullName;
            Source = Root / "src";
            _ = Source.Create();
        }

        /// <summary>Gets the temporary directory owned by this fixture.</summary>
        public DirectoryPath Root { get; }

        /// <summary>Gets the source root visible to the command.</summary>
        public DirectoryPath Source { get; }

        /// <summary>Gets the requested URI, or null if the transport was not used.</summary>
        public Uri? RequestUri { get; private set; }

        /// <summary>Gets the user-agent sent by the command.</summary>
        public string? UserAgent { get; private set; }

        /// <summary>Gets the status returned by the in-memory transport.</summary>
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        /// <summary>Gets the exception to throw instead of responding, when provided.</summary>
        public Exception? RequestError { get; init; }

        /// <summary>Gets the response stream when the test needs to control individual reads.</summary>
        public Stream? ResponseBody { get; init; }

        /// <summary>Gets the command's progress and help text.</summary>
        public string Output => _output.ToString();

        /// <summary>Gets the command's error text.</summary>
        public string Errors => _errors.ToString();

        /// <summary>Runs the command against this fixture.</summary>
        /// <param name="args">Command-line arguments.</param>
        /// <param name="cancellationToken">Test cancellation token.</param>
        /// <returns>The command's exit code.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<int> RunAsync(string[] args, CancellationToken cancellationToken) =>
            RefreshProgram.RunAsync(args, Source / "tools" / "bin", GetClient, _output, _errors, cancellationToken);

        /// <inheritdoc/>
        public void Dispose()
        {
            _output.Dispose();
            _errors.Dispose();
            _client?.Dispose();
            Directory.Delete(Root, true);
        }

        /// <summary>Returns the client backed by the fixture's in-memory transport.</summary>
        /// <returns>A client that never uses the network.</returns>
        private HttpClient GetClient() => _client ??= RefreshProgram.CreateClient(new StubHandler(this));

        /// <summary>Returns a canned asset while recording the request.</summary>
        /// <param name="fixture">Command fixture receiving the request.</param>
        private sealed class StubHandler(RefreshFixture fixture) : HttpMessageHandler
        {
            /// <inheritdoc/>
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                fixture.RequestUri = request.RequestUri;
                fixture.UserAgent = request.Headers.UserAgent.ToString();
                return fixture.RequestError is { } exception
                    ? Task.FromException<HttpResponseMessage>(exception)
                    : Task.FromResult(new HttpResponseMessage(fixture.Status) { Content = fixture.ResponseBody is { } body ? new StreamContent(body) : new ByteArrayContent(Asset) });
            }
        }
    }

    /// <summary>Supplies a fixed number of bytes per read and can fail after the first successful read.</summary>
    /// <param name="payload">Response bytes.</param>
    private sealed class ChunkedBody(byte[] payload) : MemoryStream(payload, writable: false)
    {
        /// <summary>Size chosen to force more than one read without matching the transfer buffer size.</summary>
        private const int ChunkBytes = 997;

        /// <summary>Gets a callback to invoke when the consumer requests more bytes after the first read.</summary>
        public Action? InterruptedRead { get; init; }

        /// <summary>Gets the number of successful reads that returned bytes.</summary>
        public int CompletedReads { get; private set; }

        /// <inheritdoc/>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (CompletedReads > 0)
            {
                InterruptedRead?.Invoke();
            }

            cancellationToken.ThrowIfCancellationRequested();
            var count = Read(buffer.Span[..Math.Min(buffer.Length, ChunkBytes)]);
            if (count > 0)
            {
                CompletedReads++;
            }

            return ValueTask.FromResult(count);
        }
    }
}
