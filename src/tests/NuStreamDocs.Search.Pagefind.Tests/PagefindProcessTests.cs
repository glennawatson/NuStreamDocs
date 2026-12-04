// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NuStreamDocs.Search.Pagefind.Tests;

/// <summary>Verifies the platform process adapter against an offline .NET command.</summary>
public sealed class PagefindProcessTests
{
    /// <summary>Output streams stay readable through normal exit and a late cancellation cleanup.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Timeout(10_000)]
    public async Task WaitForExitAsync_DotnetInfo_ReportsNormalExit(CancellationToken cancellationToken)
    {
        var runtimeDirectory = new DirectoryInfo(RuntimeEnvironment.GetRuntimeDirectory());
        var hostDirectory = runtimeDirectory.Parent!.Parent!.Parent!.FullName;
        var hostName = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var command = new ProcessStartInfo { FileName = Path.Combine(hostDirectory, hostName), UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        command.ArgumentList.Add("--info");
        using var process = new PagefindProcess();
        process.Start(command);
        await using MemoryStream stdout = new();
        await using MemoryStream stderr = new();

        await Task.WhenAll(process.StandardOutput.CopyToAsync(stdout, cancellationToken), process.StandardError.CopyToAsync(stderr, cancellationToken));
        var status = await process.WaitForExitAsync(cancellationToken);
        process.KillIfRunning();

        await Assert.That(status.ExitCode).IsEqualTo(0);
        await Assert.That(status.Signal).IsNull();
        await Assert.That(Encoding.UTF8.GetString(stdout.ToArray())).Contains(".NET");
        await Assert.That(stderr.Length).IsEqualTo(0);
    }
}
