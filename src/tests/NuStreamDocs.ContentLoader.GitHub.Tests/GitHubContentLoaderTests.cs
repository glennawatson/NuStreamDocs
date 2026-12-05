// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using CsCheck;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.ContentLoader.Tests;

namespace NuStreamDocs.ContentLoader.GitHub.Tests;

/// <summary>Coverage for <see cref="GitHubContentLoader"/> and <see cref="GitHubReleasesContentLoader"/> against canned API responses.</summary>
public class GitHubContentLoaderTests
{
    /// <summary>Name of the repository owner argument.</summary>
    private const string OwnerField = "owner";

    /// <summary>Name of the repository name argument.</summary>
    private const string RepoField = "repo";

    /// <summary>Name of the repository reference argument.</summary>
    private const string ReferenceField = "reference";

    /// <summary>The repository response used to exercise API and raw-file requests together.</summary>
    private const string SingleFileTree = """{"tree":[{"path":"docs/index.md","type":"blob"}]}""";

    /// <summary>The release response used to exercise repeated changelog loads.</summary>
    private const string SingleRelease = """[{"tag_name":"v1","body":"# Remote"}]""";

    /// <summary>Mounts repository documentation under the same local directory.</summary>
    private const string ProductPrefix = "product";

    /// <summary>The host used for GitHub metadata requests.</summary>
    private const string ApiHost = "api.github.com";

    /// <summary>Gets the repository reference used by loader tests.</summary>
    private static GitHubRepoRef SampleRepo => new([.. "acme"u8], [.. "widgets"u8], [.. "main"u8]);

    /// <summary>Only Markdown blobs in the source directory are fetched, with file bytes and names preserved.</summary>
    /// <param name="cancellationToken">Cancellation for generated cases and the local HTTP client.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task GeneratedTreeNamesKeepTheirUrlComponentAndLocalRoute(CancellationToken cancellationToken)
    {
        const int NameLimit = 12;
        const int Samples = 96;
        const int ExactRequestCount = 2;
        var names = Gen.String[Gen.Char['α', 'ω'], 1, NameLimit];
        var separators = Gen.OneOf(string.Empty, "#", "?", "%20", "#?%20");
        await Gen.Select(names, separators, Gen.Bool).SampleAsync(
            async (name, reserved, trailingSlash) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = $"{name}{reserved}-guide.MD";
                var jsonFile = JsonEncodedText.Encode(file).ToString();
                var tree = $$"""
                    {"tree":[{"type":"tree","path":"docs/ignored.md"},
                             {"type":"blob","path":"docs-extra/ignored.md"},
                             {"type":"blob","path":"docs/ignored.txt"},
                             {"path":"docs/nested/{{jsonFile}}","type":"blob"}]}
                    """;
                using var handler = new StubHandler(uri => uri.Host == ApiHost
                    ? (HttpStatusCode.OK, tree)
                    : (HttpStatusCode.OK, Uri.UnescapeDataString(uri.AbsolutePath)));

                var loader = new GitHubContentLoader(
                    SampleRepo,
                    trailingSlash ? "docs/" : "docs",
                    ProductPrefix,
                    [],
                    () => handler.Client,
                    NullLogger.Instance);
                var pages = await loader.LoadAsync(new(default), cancellationToken);

                await Assert.That(handler.Requests.Count).IsEqualTo(ExactRequestCount);
                await Assert.That(pages).HasSingleItem();
                await Assert.That(pages[0].RelativePath.Value).IsEqualTo($"{ProductPrefix}/nested/{file}");
                await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).IsEqualTo($"/acme/widgets/main/docs/nested/{file}");
                var rawRequest = handler.Requests[1].RequestUri!;
                await Assert.That(rawRequest.Query).IsEqualTo(string.Empty);
                await Assert.That(rawRequest.Fragment).IsEqualTo(string.Empty);
            },
            iter: Samples);
    }

    /// <summary>Release pages keep tag-based routes and each body's own title and content.</summary>
    /// <param name="cancellationToken">Cancellation for generated cases and the local HTTP client.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task GeneratedGitHubReleasesMapTagsFrontmatterAndBody(CancellationToken cancellationToken)
    {
        const int MaxVersion = 999;
        const int Samples = 64;
        await Gen.Select(Gen.Int[1, MaxVersion], Gen.Bool).SampleAsync(
            async (version, preview) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var tag = string.Create(CultureInfo.InvariantCulture, $"v{version}");
                var title = $"Release {tag}";
                var body = $"# Changes for {tag}";
                var releases = $$"""[{"tag_name":"{{tag}}","name":"{{title}}","prerelease":{{(preview ? "true" : "false")}},"body":"{{body}}"}]""";
                using var handler = new StubHandler(_ => (HttpStatusCode.OK, releases));
                var repo = SampleRepo;
                GitHubReleasesContentLoader loader = new(repo.Owner, repo.Repo, "changes", [], () => handler.Client, NullLogger.Instance);
                var pages = await loader.LoadAsync(new(default), cancellationToken);

                await Assert.That(pages).HasSingleItem();
                await Assert.That(pages[0].RelativePath.Value).IsEqualTo($"changes/{tag}.md");
                var markdown = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
                await Assert.That(markdown).Contains($"name: \"{title}\"");
                await Assert.That(markdown).Contains($"tag_name: \"{tag}\"");
                await Assert.That(markdown).Contains(body);
            },
            iter: Samples);
    }

    /// <summary>The repo loader walks the tree, keeps the Markdown blobs under the source path, and mounts them under the route prefix.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RepoLoaderPullsMarkdownUnderPath()
    {
        const string Tree = """
                            {"tree":[
                                {"path":"README.md","type":"blob"},
                                {"path":"docs","type":"tree"},
                                {"path":"docs/index.md","type":"blob"},
                                {"path":"docs/guide/setup.md","type":"blob"},
                                {"path":"docs/logo.png","type":"blob"}],"truncated":false}
                            """;
        using var handler = new StubHandler(static uri =>
            uri.Host == ApiHost
                ? (HttpStatusCode.OK, Tree)
                : (HttpStatusCode.OK, $"# {uri.AbsolutePath}"));

        var loader = new GitHubContentLoader(
            SampleRepo,
            (PathSegment)"docs",
            (PathSegment)ProductPrefix,
            [],
            () => handler.Client,
            NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), CancellationToken.None);
        var routes = Array.ConvertAll(pages, static page => page.RelativePath.Value);
        Array.Sort(routes, StringComparer.Ordinal);

        await Assert.That(string.Join(",", routes)).IsEqualTo("product/guide/setup.md,product/index.md");
        await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).StartsWith("# /");
        await Assert.That(handler.SeenUserAgent).IsTrue();
    }

    /// <summary>A token adds an Authorization header to every request.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TokenAddsAuthorizationHeader()
    {
        using var handler = new StubHandler(static _ => (HttpStatusCode.OK, "{\"tree\":[]}"));
        var loader = new GitHubContentLoader(
            SampleRepo,
            (PathSegment)"docs",
            (PathSegment)ProductPrefix,
            [.. "ghp_secret"u8],
            () => handler.Client,
            NullLogger.Instance);

        _ = await loader.LoadAsync(new(default), CancellationToken.None);
        await Assert.That(handler.SeenAuthorization).IsEqualTo("Bearer ghp_secret");
    }

    /// <summary>A failed tree or release request does not leak its token onto the caller's next request.</summary>
    /// <param name="cancellationToken">Cancels both requests.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedAccessTokensStayOnTheirOwnFailedRequest(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaximumTokenLength = 48;
        await Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumTokenLength], Gen.Bool).SampleAsync(
            async (secret, releases) =>
            {
                using var handler = new StubHandler(static _ => (HttpStatusCode.NotFound, "not found"));
                var loader = CreateLoader(releases, Encoding.UTF8.GetBytes(secret), handler.Client);
                await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<ContentLoaderException>();
                await Assert.That(handler.Requests[0].Headers.Authorization?.ToString()).IsEqualTo($"Bearer {secret}");
                using var retry = await handler.Client.GetAsync(new Uri("https://example.test/unrelated"), cancellationToken);
                await Assert.That(retry.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
                await Assert.That(handler.Requests[^1].Headers.Authorization).IsNull();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>An invalid repo reference is rejected by the constructor.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InvalidRepoRefRejected() =>
        await Assert.That(static () => new GitHubContentLoader(new([], [.. "r"u8], [.. "main"u8]), default, default))
            .Throws<ArgumentException>();

    /// <summary>A missing or empty part of the tree reference is always rejected.</summary>
    /// <param name="field">Invalid part of the repository reference.</param>
    /// <param name="useNull">Whether the supplied bytes are null or empty.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(OwnerField, false)]
    [Arguments(OwnerField, true)]
    [Arguments(RepoField, false)]
    [Arguments(RepoField, true)]
    [Arguments(ReferenceField, false)]
    [Arguments(ReferenceField, true)]
    public async Task RepoConstructor_MissingComponent_RejectsReference(string field, bool useNull)
    {
        byte[] absent = useNull ? null! : [];
        var repo = new GitHubRepoRef(
            field == OwnerField ? absent : SampleRepo.Owner,
            field == RepoField ? absent : SampleRepo.Repo,
            field == ReferenceField ? absent : SampleRepo.Reference);

        await Assert.That(() => new GitHubContentLoader(repo, default, default)).Throws<ArgumentException>();
    }

    /// <summary>The releases loader requires both repository identity fields.</summary>
    /// <param name="field">Invalid part of the repository identity.</param>
    /// <param name="useNull">Whether the supplied bytes are null or empty.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(OwnerField, false)]
    [Arguments(OwnerField, true)]
    [Arguments(RepoField, false)]
    [Arguments(RepoField, true)]
    public async Task ReleaseConstructor_MissingIdentity_RejectsRepository(string field, bool useNull)
    {
        byte[] absent = useNull ? null! : [];
        var owner = field == OwnerField ? absent : SampleRepo.Owner;
        var repo = field == RepoField ? absent : SampleRepo.Repo;

        await Assert.That(() => new GitHubReleasesContentLoader(owner, repo, ProductPrefix)).Throws<ArgumentException>();
    }

    /// <summary>Constructors without an explicit transport identify their loaders and reuse the default requester.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Constructors_UseDefaultRequesterAndNames()
    {
        GitHubContentLoader defaults = new(SampleRepo, default, default);
        GitHubContentLoader authenticated = new(SampleRepo, default, default, [.. "fake-token"u8], NullLogger.Instance);
        GitHubReleasesContentLoader publicReleases = new(SampleRepo.Owner, SampleRepo.Repo, ProductPrefix);
        GitHubReleasesContentLoader releases = new(SampleRepo.Owner, SampleRepo.Repo, ProductPrefix, [], NullLogger.Instance);

        await Assert.That(defaults.GetHttpClient()).IsSameReferenceAs(authenticated.GetHttpClient());
        await Assert.That(defaults.Name.SequenceEqual("github"u8)).IsTrue();
        await Assert.That(releases.Name.SequenceEqual("github-releases"u8)).IsTrue();
        await Assert.That(publicReleases.Name.SequenceEqual(releases.Name)).IsTrue();
    }

    /// <summary>A repository without Markdown does not make raw-file requests.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadAsync_NoMarkdown_ReturnsNoPages(CancellationToken cancellationToken)
    {
        using var handler = new StubHandler(static _ => (HttpStatusCode.OK, """{"tree":[{"type":"blob","path":"logo.png"}]}"""));
        GitHubContentLoader loader = new(SampleRepo, default, default, [], () => handler.Client, NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), cancellationToken);

        await Assert.That(pages).IsEmpty();
        await Assert.That(handler.Requests.Count).IsEqualTo(1);
    }

    /// <summary>The loader waits for a pending tree response and uses the completed content.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadAsync_PendingTreeResponse_WaitsForContent(CancellationToken cancellationToken)
    {
        var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new StubHandler(static _ => (HttpStatusCode.OK, """{"tree":[]}"""), response.Task);
        GitHubContentLoader loader = new(SampleRepo, default, default, [], () => handler.Client, NullLogger.Instance);

        var pending = loader.LoadAsync(new(default), cancellationToken);
        await Assert.That(pending.IsCompleted).IsFalse();
        response.SetResult();

        await Assert.That(await pending).IsEmpty();
    }

    /// <summary>A caller-supplied client may return response headers before the body has been buffered.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadAsync_UnbufferedTreeBody_WaitsForBody(CancellationToken cancellationToken)
    {
        var bodyReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using StreamingClient client = new(bodyReady.Task);
        GitHubContentLoader loader = new(SampleRepo, default, default, [], () => client, NullLogger.Instance);

        var pending = loader.LoadAsync(new(default), cancellationToken);
        await Assert.That(pending.IsCompleted).IsFalse();
        bodyReady.SetResult();

        await Assert.That(await pending).IsEmpty();
    }

    /// <summary>The releases loader maps each release to a tag-routed changelog page with the notes as the body.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReleasesLoaderProducesChangelogPages()
    {
        const int ExpectedPageCount = 2;
        const string Releases = """
                                [{"name":"1.2.0","tag_name":"v1.2.0","prerelease":false,"body":"## Changes\n\n- thing"},
                                 {"name":"1.1.0","tag_name":"v1.1.0","prerelease":false,"body":"older"}]
                                """;
        using var handler = new StubHandler(static _ => (HttpStatusCode.OK, Releases));
        var repo = SampleRepo;

        var loader = new GitHubReleasesContentLoader(
            repo.Owner,
            repo.Repo,
            (PathSegment)"changelog",
            [],
            () => handler.Client,
            NullLogger.Instance);

        var pages = await loader.LoadAsync(new(default), CancellationToken.None);

        await Assert.That(pages.Length).IsEqualTo(ExpectedPageCount);
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo("changelog/v1.2.0.md");
        var md = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
        await Assert.That(md).Contains("tag_name: \"v1.2.0\"");
        await Assert.That(md).Contains("## Changes");
        await Assert.That(md).DoesNotContain("body:");
    }

    /// <summary>Repeated loads leave the supplied client usable by its owner.</summary>
    /// <param name="releases">True for releases; false for repository documents.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SuppliedClientSupportsRepeatedLoads(bool releases, CancellationToken cancellationToken)
    {
        const int LoadCount = 2;
        using var handler = new StubHandler(RespondWithContent);
        var loader = CreateLoader(releases, [], handler.Client);

        for (var i = 0; i < LoadCount; i++)
        {
            var pages = await loader.LoadAsync(new(default), cancellationToken);
            await Assert.That(pages.Length).IsEqualTo(1);
            await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).Contains("# Remote");
        }

        using var response = await handler.Client.GetAsync(new Uri("https://api.github.com/"), cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    /// <summary>Repository and release tokens stay scoped to each request on a shared caller client.</summary>
    /// <param name="releases">True for releases; false for repository documents.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SuppliedClientKeepsTokensIsolated(bool releases, CancellationToken cancellationToken)
    {
        using var handler = new StubHandler(RespondWithContent);
        byte[][] tokens = [[.. "first"u8], [.. "second"u8], []];
        string?[] expected = ["Bearer first", "Bearer second", null];

        for (var i = 0; i < tokens.Length; i++)
        {
            var start = handler.Requests.Count;
            var loader = CreateLoader(releases, tokens[i], handler.Client);
            _ = await loader.LoadAsync(new(default), cancellationToken);

            for (var request = start; request < handler.Requests.Count; request++)
            {
                await Assert.That(handler.Requests[request].Headers.Authorization?.ToString()).IsEqualTo(expected[i]);
                await Assert.That(handler.Requests[request].Headers.UserAgent.ToString()).IsEqualTo("NuStreamDocs-ContentLoader");
            }
        }

        await Assert.That(handler.Client.DefaultRequestHeaders.Authorization).IsNull();
        await Assert.That(handler.Client.DefaultRequestHeaders.UserAgent).IsEmpty();
    }

    /// <summary>Transport failures leave supplied clients usable by their owner.</summary>
    /// <param name="releases">True for releases; false for repository documents.</param>
    /// <param name="rawFailure">True to fail a raw-file fetch after a successful tree request.</param>
    /// <param name="source">Expected loader name in the error event.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the test.</returns>
    [Test]
    [Arguments(false, false, "github")]
    [Arguments(false, true, "raw-document")]
    [Arguments(true, false, "http")]
    public async Task SuppliedClientSurvivesFailure(bool releases, bool rawFailure, string source, CancellationToken cancellationToken)
    {
        using var handler = new StubHandler(uri =>
            rawFailure && uri.Host == ApiHost
                ? (HttpStatusCode.OK, SingleFileTree)
                : (HttpStatusCode.InternalServerError, "failure"));
        var logger = new FetchFailureLogger();
        var loader = CreateLoader(releases, [], handler.Client, logger);
        var error = await Assert.That(async () => _ = await loader.LoadAsync(new(default), cancellationToken)).Throws<ContentLoaderException>();
        await logger.AssertFailureAsync(source, handler.Requests[^1].RequestUri!.AbsoluteUri, error);

        using var response = await handler.Client.GetAsync(new Uri("https://raw.githubusercontent.com/"), cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.InternalServerError);
    }

    /// <summary>Builds a loader that uses the supplied client.</summary>
    /// <param name="releases">True for releases; false for repository documents.</param>
    /// <param name="token">Personal access token, or empty for unauthenticated requests.</param>
    /// <param name="client">Caller-owned client.</param>
    /// <param name="logger">Optional logger for the failed request.</param>
    /// <returns>The configured loader.</returns>
    private static IContentLoader CreateLoader(bool releases, byte[] token, HttpClient client, ILogger? logger = null)
    {
        var repo = SampleRepo;
        logger ??= NullLogger.Instance;
        return releases
            ? new GitHubReleasesContentLoader(repo.Owner, repo.Repo, "changelog", token, () => client, logger)
            : new GitHubContentLoader(repo, "docs", ProductPrefix, token, () => client, logger);
    }

    /// <summary>Returns content appropriate to the GitHub API or raw-content endpoint.</summary>
    /// <param name="uri">Requested endpoint.</param>
    /// <returns>The response status and body.</returns>
    private static (HttpStatusCode Status, string Body) RespondWithContent(Uri uri) =>
        (HttpStatusCode.OK, uri switch
        {
            { Host: "raw.githubusercontent.com" } => "# Remote",
            var endpoint when endpoint.AbsolutePath.EndsWith("/releases", StringComparison.Ordinal) => SingleRelease,
            _ => SingleFileTree
        });

    /// <summary>A supplied client that exposes unbuffered response bodies.</summary>
    /// <param name="bodyReady">Completes when the body can be read.</param>
    private sealed class StreamingClient(Task bodyReady) : HttpClient(new StubHandler(static _ => throw new InvalidOperationException("Unexpected buffered request.")))
    {
        /// <inheritdoc/>
        public override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new DeferredTreeContent(bodyReady) });
        }
    }

    /// <summary>An empty tree whose body is populated asynchronously.</summary>
    /// <param name="bodyReady">Completes when the payload can be written.</param>
    private sealed class DeferredTreeContent(Task bodyReady) : HttpContent
    {
        /// <summary>Payload returned by the deferred stream.</summary>
        private static readonly byte[] Payload = [.. """{"tree":[]}"""u8];

        /// <inheritdoc/>
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        /// <inheritdoc/>
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            await bodyReady.WaitAsync(cancellationToken);
            await stream.WriteAsync(Payload, cancellationToken);
        }

        /// <inheritdoc/>
        protected override bool TryComputeLength(out long length)
        {
            length = Payload.Length;
            return true;
        }
    }

    /// <summary>A canned-response handler keyed on the request URI; records the GitHub headers it sees.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        /// <summary>Selects the response for each requested endpoint.</summary>
        private readonly Func<Uri, (HttpStatusCode Status, string Body)> _respond;

        /// <summary>Completes when the fixture may send its response.</summary>
        private readonly Task _responseReady;

        /// <summary>Initializes a new instance of the <see cref="StubHandler"/> class.</summary>
        /// <param name="respond">Selects the response for each request.</param>
        public StubHandler(Func<Uri, (HttpStatusCode Status, string Body)> respond)
            : this(respond, Task.CompletedTask)
        {
        }

        /// <summary>Initializes a new instance of the <see cref="StubHandler"/> class.</summary>
        /// <param name="respond">Selects the response for each request.</param>
        /// <param name="responseReady">Completes when the handler may send the response.</param>
        public StubHandler(Func<Uri, (HttpStatusCode Status, string Body)> respond, Task responseReady)
        {
            _respond = respond;
            _responseReady = responseReady;
        }

        /// <summary>Gets the reusable client owned by this fixture.</summary>
        public HttpClient Client => field ??= new(this, false);

        /// <summary>Gets the requests observed by the handler.</summary>
        public List<HttpRequestMessage> Requests { get; } = [];

        /// <summary>Gets a value indicating whether a <c>User-Agent</c> header was seen.</summary>
        public bool SeenUserAgent { get; private set; }

        /// <summary>Gets the last <c>Authorization</c> header value seen, or null.</summary>
        public string? SeenAuthorization { get; private set; }

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await _responseReady.WaitAsync(cancellationToken);
            Requests.Add(request);
            if (request.Headers.UserAgent.Count > 0 || request.Headers.Contains("User-Agent"))
            {
                SeenUserAgent = true;
            }

            SeenAuthorization = request.Headers.Authorization?.ToString();

            var (status, body) = _respond(request.RequestUri!);
            return new(status) { Content = new StringContent(body, Encoding.UTF8) };
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Client.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
