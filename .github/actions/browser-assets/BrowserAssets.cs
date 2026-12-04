#:property TargetFramework=net11.0

using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

if (args is not (["--check"] or ["--sync"]))
{
    Console.Error.WriteLine("From the repository root, pass either --check or --sync.");
    return 2;
}

var sync = args[0] == "--sync";
using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
var token = cancellation.Token;
using var http = new HttpClient();
http.DefaultRequestHeaders.UserAgent.ParseAdd("NuStreamDocs-BrowserAssets/1.0");

await Task.WhenAll(CheckCdnAsync(), SyncMaterialAsync(), SyncLunrAsync(), SyncSqliteAsync(), SyncPagefindAsync());
return 0;

async Task CheckCdnAsync()
{
    string[] options =
    [
        "src/NuStreamDocs.Arithmatex.MathJax/MathJaxOptions.cs",
        "src/NuStreamDocs.Icons.FontAwesome/FontAwesomeOptions.cs",
        "src/NuStreamDocs.Lightbox/LightboxOptions.cs",
        "src/NuStreamDocs.Mermaid/MermaidOptions.cs",
    ];

    foreach (var path in options)
    {
        var source = await File.ReadAllTextAsync(path, token);
        var urls = AssetPatterns.CdnUrl().Matches(source);
        if (urls.Count == 0)
        {
            throw new InvalidDataException($"No pinned CDN asset in {path}.");
        }

        foreach (var url in urls.Cast<Match>())
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url.Value);
            using var response = await http.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            var isCss = url.Value.EndsWith(".css", StringComparison.Ordinal);
            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (!response.Headers.TryGetValues("x-jsd-version", out var versions)
                || !versions.Contains(url.Groups["version"].Value, StringComparer.Ordinal)
                || (isCss ? contentType != "text/css" : contentType is not ("application/javascript" or "text/javascript")))
            {
                throw new InvalidDataException($"Unexpected version or media type at {url.Value}.");
            }

            Console.WriteLine(url.Value);
        }
    }
}

async Task SyncMaterialAsync()
{
    const string Theme = "src/NuStreamDocs.Theme.Material/Templates/";
    var notice = await File.ReadAllTextAsync(Theme + "THIRD_PARTY_NOTICES.md", token);
    var version = ReadPin(notice, @"mkdocs-material (?<value>\d+\.\d+\.\d+) wheel");
    using var release = await GetJsonAsync($"https://pypi.org/pypi/mkdocs-material/{version}/json");
    var wheel = release.RootElement.GetProperty("urls").EnumerateArray()
        .Single(file => file.GetProperty("packagetype").GetString() == "bdist_wheel");
    var bytes = await http.GetByteArrayAsync(new Uri(wheel.GetProperty("url").GetString()!), token);
    var digest = wheel.GetProperty("digests").GetProperty("sha256").GetString();
    if (!string.Equals(digest, Convert.ToHexStringLower(SHA256.HashData(bytes)), StringComparison.Ordinal))
    {
        throw new InvalidDataException($"MkDocs Material {version} wheel does not match its PyPI SHA-256.");
    }

    using var archive = new ZipArchive(new MemoryStream(bytes));
    string[] assets = ["javascripts/material.min.js", "stylesheets/material.min.css", "stylesheets/palette.min.css"];
    string[] prefixes = ["bundle.", "main.", "palette."];
    foreach (var (asset, prefix) in assets.Zip(prefixes))
    {
        var folder = asset[..(asset.IndexOf('/', StringComparison.Ordinal) + 1)];
        var entry = archive.Entries.Single(file =>
            file.FullName.StartsWith($"material/templates/assets/{folder}{prefix}", StringComparison.Ordinal)
            && file.Name.EndsWith(Path.GetExtension(asset), StringComparison.Ordinal));
        await using var input = await entry.OpenAsync(token);
        using var output = new MemoryStream();
        await input.CopyToAsync(output, token);
        await ApplyAsync(Theme + "assets/" + asset, output.ToArray());
    }
}

async Task SyncLunrAsync()
{
    const string Project = "src/NuStreamDocs.Search.Lunr/";
    var source = await File.ReadAllTextAsync(Project + "LunrAssets.cs", token);
    var version = ReadPin(source, """PinnedVersion = "(?<value>\d+\.\d+\.\d+)";""");
    var bytes = await http.GetByteArrayAsync(new Uri($"https://cdn.jsdelivr.net/npm/lunr@{version}/lunr.min.js"), token);
    await ApplyAsync(Project + "Assets/lunr.min.js", bytes);
}

async Task SyncSqliteAsync()
{
    const string Project = "src/NuStreamDocs.Search.Sqlite/";
    var projectPath = Project + "NuStreamDocs.Search.Sqlite.csproj";
    var source = await File.ReadAllTextAsync(projectPath, token);
    var version = ReadPin(source, @"<SqlJsHttpVfsVersion>(?<value>\d+\.\d+\.\d+)</SqlJsHttpVfsVersion>");
    using var release = await GetJsonAsync($"https://registry.npmjs.org/sql.js-httpvfs/{version}");
    var package = release.RootElement.GetProperty("dist");
    var bytes = await http.GetByteArrayAsync(new Uri(package.GetProperty("tarball").GetString()!), token);
    var integrity = "sha512-" + Convert.ToBase64String(SHA512.HashData(bytes));
    if (package.GetProperty("integrity").GetString() != integrity)
    {
        throw new InvalidDataException($"sql.js-httpvfs {version} does not match its npm integrity hash.");
    }

    await using var archive = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
    await using var tar = new TarReader(archive);
    var assets = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["package/dist/index.js"] = "sql.js-httpvfs.js",
        ["package/dist/sqlite.worker.js"] = "sqlite.worker.js",
    };
    while (await tar.GetNextEntryAsync(cancellationToken: token) is { } entry)
    {
        if (assets.Remove(entry.Name, out var path))
        {
            using var output = new MemoryStream();
            await entry.DataStream!.CopyToAsync(output, token);
            await ApplyAsync(Project + "Assets/" + path, output.ToArray());
        }
    }

    if (assets.Count != 0)
    {
        throw new InvalidDataException($"Missing JavaScript in sql.js-httpvfs {version}: {string.Join(", ", assets.Keys)}.");
    }

    var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
    const string HashProperty = @"<SqlJsHttpVfsSha256>(?<value>[\da-f]{64})</SqlJsHttpVfsSha256>";
    await ApplyTextAsync(projectPath, source.Replace(ReadPin(source, HashProperty), sha256, StringComparison.Ordinal));
    await SyncVersionAsync(Project + "SqliteAssets.cs", """PinnedRuntimeVersion = "(?<value>\d+\.\d+\.\d+)";""", version);
    await SyncVersionAsync(Project + "Assets/VENDORED.md", @"(?m)^- Version: (?<value>\d+\.\d+\.\d+)$", version);
}

async Task SyncPagefindAsync()
{
    const string Project = "src/NuStreamDocs.Search.Pagefind/";
    var projectPath = Project + "NuStreamDocs.Search.Pagefind.csproj";
    var source = await File.ReadAllTextAsync(projectPath, token);
    var version = ReadPin(source, @"<PagefindVersion>(?<value>\d+\.\d+\.\d+)</PagefindVersion>");
    using var release = await GetJsonAsync($"https://api.github.com/repos/Pagefind/pagefind/releases/tags/v{version}");
    var digests = release.RootElement.GetProperty("assets").EnumerateArray()
        .ToDictionary(asset => asset.GetProperty("name").GetString()!, asset => asset.GetProperty("digest").GetString(), StringComparer.Ordinal);
    foreach (var archive in XDocument.Parse(source).Descendants("PagefindArchive"))
    {
        var filename = $"pagefind-v{version}-{archive.Attribute("RustTarget")?.Value}.tar.gz";
        var digest = digests[filename];
        if (digest is null || !AssetPatterns.ReleaseDigest().IsMatch(digest))
        {
            throw new InvalidDataException($"No GitHub SHA-256 for {filename}.");
        }

        source = source.Replace(archive.Attribute("Sha256")!.Value, digest["sha256:".Length..], StringComparison.OrdinalIgnoreCase);
    }

    await ApplyTextAsync(projectPath, source);
    await SyncVersionAsync(Project + "PagefindCli.cs", """PinnedVersion => "(?<value>\d+\.\d+\.\d+)";""", version);
}

async Task<JsonDocument> GetJsonAsync(string url)
{
    var uri = new Uri(url);
    using var request = new HttpRequestMessage(HttpMethod.Get, uri);
    if (uri is { Scheme: "https", Host: "api.github.com" }
        && Environment.GetEnvironmentVariable("GITHUB_TOKEN") is { Length: > 0 } githubToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", githubToken);
    }

    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
    response.EnsureSuccessStatusCode();
    await using var content = await response.Content.ReadAsStreamAsync(token);
    return await JsonDocument.ParseAsync(content, cancellationToken: token);
}

async Task SyncVersionAsync(string path, string pattern, string version)
{
    var source = await File.ReadAllTextAsync(path, token);
    var old = ReadPin(source, pattern);
    await ApplyTextAsync(path, source.Replace(old, version, StringComparison.Ordinal));
}

Task ApplyTextAsync(string path, string text) => ApplyAsync(path, Encoding.UTF8.GetBytes(text));

async Task ApplyAsync(string path, byte[] expected)
{
    var actual = await File.ReadAllBytesAsync(path, token);
    if (actual.AsSpan().SequenceEqual(expected))
    {
        Console.WriteLine($"Verified {path}");
        return;
    }

    if (!sync)
    {
        throw new InvalidDataException($"{path} does not match its pin. Run dotnet run --file .github/actions/browser-assets/BrowserAssets.cs -- --sync");
    }

    await File.WriteAllBytesAsync(path, expected, token);
    Console.WriteLine($"Updated {path}");
}

static string ReadPin(string source, string pattern)
{
    var pin = Regex.Match(source, pattern).Groups["value"];
    return pin.Success ? pin.Value : throw new InvalidDataException($"No pin matching {pattern}.");
}

internal static partial class AssetPatterns
{
    [GeneratedRegex("""https://cdn\.jsdelivr\.net/npm/@?[\w./-]+@(?<version>\d+\.\d+\.\d+)/[^"\s]+""")]
    internal static partial Regex CdnUrl();

    [GeneratedRegex(@"\Asha256:[\da-f]{64}\z")]
    internal static partial Regex ReleaseDigest();
}
