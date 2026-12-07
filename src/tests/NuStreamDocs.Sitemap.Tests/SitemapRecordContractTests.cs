// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;

namespace NuStreamDocs.Sitemap.Tests;

/// <summary>Checks how redirect options select configuration and page sources.</summary>
public class SitemapRecordContractTests
{
    /// <summary>Each source switch independently controls whether its URL is published.</summary>
    /// <param name="cancellationToken">Cancels fixture writes, discovery and finalization.</param>
    /// <returns>The generated redirect checks.</returns>
    [Test]
    public async Task ConfigAndFrontmatterSourcesCanBeEnabledIndependently(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaximumLength = 16;
        var label = Gen.String[Gen.Char['a', 'z'], 1, MaximumLength];
        await Gen.Select(label, Gen.Bool, Gen.Bool).SampleAsync(
            async (name, config, aliases) =>
            {
                var directory = Directory.CreateTempSubdirectory();
                try
                {
                    var input = directory.CreateSubdirectory("docs").FullName;
                    var output = directory.CreateSubdirectory("site").FullName;
                    var options = RedirectsOptions.Default with
                    {
                        ConfigFileName = $"{name}.yml",
                        AliasFrontmatterKey = $"aliases-{name}",
                        LoadConfigFile = config,
                        ScanFrontmatterAliases = aliases,
                    };
                    var oldPage = $"old-{name}.html";
                    var configPage = $"cfg-{name}.html";
                    var page = $"{name}.md";
                    await File.WriteAllTextAsync(Path.Combine(input, options.ConfigFileName), $"{configPage}: /new.html\n", cancellationToken);
                    await File.WriteAllTextAsync(Path.Combine(input, page), $"---\n{options.AliasFrontmatterKey}: [{oldPage}]\n---\n# Guide", cancellationToken);
                    var plugin = new RedirectsPlugin(options, []);
                    await plugin.DiscoverAsync(new(input, output, [], new()), cancellationToken);
                    await plugin.FinalizeAsync(new(output, []), cancellationToken);
                    return File.Exists(Path.Combine(output, oldPage)) == aliases && File.Exists(Path.Combine(output, configPage)) == config;
                }
                finally
                {
                    directory.Delete(true);
                }
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }
}
