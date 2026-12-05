// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Autorefs.Tests;

/// <summary>Behavior tests for <c>AutorefsRegistry</c>.</summary>
public class AutorefsRegistryTests
{
    /// <summary>Gets the IntroAnchor fixture value.</summary>
    private static ReadOnlySpan<byte> IntroAnchorBytes => "intro"u8;

    /// <summary>Gets the page address shared by the bulk registration tests.</summary>
    private static ReadOnlySpan<byte> GuideUrl => "/guide/"u8;

    /// <summary>Registering with a fragment yields a hash-suffixed URL.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RegisterWithFragmentYieldsSuffix()
    {
        AutorefsRegistry registry = new();
        registry.Register(IntroAnchorBytes, [.. "guide/intro.html"u8], IntroAnchorBytes);

        await Assert.That(registry.TryResolve(IntroAnchorBytes, out var url)).IsTrue();
        await Assert.That(url.AsSpan().SequenceEqual("guide/intro.html#intro"u8)).IsTrue();
    }

    /// <summary>Registering without a fragment yields a bare URL.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RegisterWithoutFragmentYieldsBareUrl()
    {
        AutorefsRegistry registry = new();
        registry.Register("home"u8, [.. "index.html"u8], default);

        await Assert.That(registry.TryResolve("home"u8, out var url)).IsTrue();
        await Assert.That(url.AsSpan().SequenceEqual("index.html"u8)).IsTrue();
    }

    /// <summary>Registering an empty ID reports an invalid argument.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RegisterRejectsEmptyId()
    {
        AutorefsRegistry registry = new();
        var error = Assert.Throws<ArgumentException>(() => registry.Register([], [.. "landing.html"u8], []));

        await Assert.That(error?.ParamName).IsEqualTo("id");
    }

    /// <summary>Resolving an unknown ID reports a miss.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryResolveReportsMiss()
    {
        AutorefsRegistry registry = new();
        await Assert.That(registry.TryResolve("missing"u8, out _)).IsFalse();
    }

    /// <summary>An unused registry is empty and a missed write leaves its destination unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnusedRegistryReportsEmpty()
    {
        AutorefsRegistry registry = new();
        ArrayBufferWriter<byte> writer = new();
        writer.Write("prefix"u8);
        registry.Clear();
        var snapshot = registry.Snapshot();

        await Assert.That(registry.Count).IsEqualTo(0);
        await Assert.That(snapshot).IsEmpty();
        await Assert.That(ReferenceEquals(snapshot, registry.Snapshot())).IsFalse();
        await Assert.That(registry.TryResolveInto(IntroAnchorBytes, writer)).IsFalse();
        await Assert.That(writer.WrittenSpan.SequenceEqual("prefix"u8)).IsTrue();
    }

    /// <summary>A captured reference keeps the original page and fragment after the registry changes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CaptureReferencesKeepsPageAndFragmentAfterClear()
    {
        AutorefsRegistry registry = new();
        await Assert.That(registry.CaptureReferences().Count).IsEqualTo(0);
        registry.Register(IntroAnchorBytes, GuideUrl.ToArray(), IntroAnchorBytes);

        var snapshot = registry.CaptureReferences();
        registry.Clear();

        await Assert.That(snapshot.Count).IsEqualTo(1);
        var (id, pageUrl, fragment) = snapshot[0];
        await Assert.That(id.Span.SequenceEqual(IntroAnchorBytes)).IsTrue();
        await Assert.That(pageUrl.Span.SequenceEqual(GuideUrl)).IsTrue();
        await Assert.That(fragment.Span.SequenceEqual(IntroAnchorBytes)).IsTrue();
        _ = Assert.Throws<IndexOutOfRangeException>(static () => _ = default(AutorefsRegistry.ReferenceSnapshot)[0]);
    }

    /// <summary>Validates all imported references before adding any of them.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RegisterOwnedPagesRejectsInvalidBatchWithoutAddingReferences()
    {
        AutorefsRegistry registry = new();
        var id = IntroAnchorBytes.ToArray();
        var url = GuideUrl.ToArray();
        _ = Assert.Throws<ArgumentNullException>(() => registry.RegisterOwnedPages([(id, url), (null!, url)]));
        _ = Assert.Throws<ArgumentNullException>(() => registry.RegisterOwnedPages([(id, url), (id, null!)]));
        _ = Assert.Throws<ArgumentException>(() => registry.RegisterOwnedPages([(id, url), ([], url)]));
        await Assert.That(registry.Count).IsEqualTo(0);

        registry.RegisterOwnedPages([(id, url)]);

        await Assert.That(registry.TryResolve(id, out var resolved)).IsTrue();
        await Assert.That(resolved).IsSameReferenceAs(url);
    }

    /// <summary>Concurrent first registrations share one index.</summary>
    /// <param name="cancellationToken">Cancels registering the fixture.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConcurrentFirstRegistrationsAreNotLost(CancellationToken cancellationToken)
    {
        const int EntryCount = 128;
        const int WorkerCount = 4;
        AutorefsRegistry registry = new();
        var page = GuideUrl.ToArray();
        await Parallel.ForAsync(
            0,
            EntryCount,
            new ParallelOptions { MaxDegreeOfParallelism = WorkerCount, CancellationToken = cancellationToken },
            (index, token) =>
            {
                token.ThrowIfCancellationRequested();
                var key = new[] { (byte)index };
                registry.Register(key, page, []);
                return ValueTask.CompletedTask;
            });

        AutorefsRegistry.RegisterUntilConcurrent(registry, [(byte)0], page, default);
        await Assert.That(registry.Count).IsEqualTo(EntryCount);
        var snapshot = registry.Snapshot();
        for (var i = 0; i < snapshot.Length; i++)
        {
            await Assert.That(snapshot[i].Url).IsSameReferenceAs(page);
        }
    }

    /// <summary>Updating an existing key at the compact limit preserves its replacement after the table grows.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PromotionKeepsExistingIdsAndTheirLatestUrls()
    {
        var registry = new AutorefsRegistry();
        const int Limit = AutorefsRegistry.CompactEntryLimit;
        var page = GuideUrl.ToArray();
        var replacement = "/other/"u8.ToArray();
        for (var i = 0; i < Limit; i++)
        {
            registry.Register([(byte)i], page, default);
        }

        registry.Register([(byte)0], replacement, default);
        await Assert.That(registry.Count).IsEqualTo(Limit);
        registry.Register([(byte)Limit], page, default);
        var snapshot = registry.Snapshot();
        await Assert.That(snapshot.Length).IsEqualTo(Limit + 1);
        var seen = new bool[Limit + 1];
        for (var i = 0; i < snapshot.Length; i++)
        {
            var (id, url) = snapshot[i];
            await Assert.That(id.Length).IsEqualTo(1);
            await Assert.That(id[0]).IsLessThanOrEqualTo((byte)Limit);
            await Assert.That(seen[id[0]]).IsFalse();
            seen[id[0]] = true;
            await Assert.That(url).IsSameReferenceAs(id[0] is 0 ? replacement : page);
        }

        AutorefsRegistry.ClearDuringInitialization(registry);
        await Assert.That(registry.Count).IsEqualTo(0);
        registry.Register([(byte)0], replacement, default);
        await Assert.That(registry.TryResolve([(byte)0], out var result)).IsTrue();
        await Assert.That(result).IsSameReferenceAs(replacement);
    }

    /// <summary>Preparing an import keeps any published references and leaves registration ready.</summary>
    /// <param name="presized">Whether the registry already has an explicit sizing policy.</param>
    /// <param name="seeded">Whether an anchor is present before preparation.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task PrepareForImport_PreservesRegisteredReferences(bool presized, bool seeded)
    {
        const int EntryCount = AutorefsRegistry.CompactEntryLimit + 1;
        var registry = presized ? new AutorefsRegistry(EntryCount) : new();
        var localPage = GuideUrl.ToArray();
        if (seeded)
        {
            registry.Register(IntroAnchorBytes, localPage, default);
        }

        AutorefsRegistry.PrepareForImport(registry, EntryCount);
        AutorefsRegistry.PrepareForImport(registry, EntryCount);
        var importedPage = "/imported/"u8.ToArray();
        registry.Register("imported"u8, importedPage, default);
        if (!presized)
        {
            // A competing preparation can reach the gate after another caller publishes the table.
            AutorefsRegistry.PrepareUntilConcurrent(registry, EntryCount);
        }

        var initialCount = seeded ? 1 : 0;
        await Assert.That(registry.Count).IsEqualTo(initialCount + 1);
        await Assert.That(registry.TryResolve(IntroAnchorBytes, out var local)).IsEqualTo(seeded);
        await Assert.That(registry.TryResolve("imported"u8, out var imported)).IsTrue();
        await Assert.That(imported).IsSameReferenceAs(importedPage);
        if (seeded)
        {
            await Assert.That(local).IsSameReferenceAs(localPage);
        }
    }

    /// <summary>Owned references reuse their parsed buffers and keep last-write behavior.</summary>
    /// <param name="initialCount">Number of distinct entries already registered.</param>
    /// <param name="presized">Whether the index uses an explicit capacity.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(0, false)]
    [Arguments(0, true)]
    [Arguments(AutorefsRegistry.CompactEntryLimit, false)]
    public async Task RegisterOwnedReference_ReusesBuffersWhenAddingAndReplacing(int initialCount, bool presized)
    {
        var registry = presized ? new AutorefsRegistry(1) : new();
        var initialUrl = GuideUrl.ToArray();
        for (var i = 0; i < initialCount; i++)
        {
            registry.Register([(byte)i], initialUrl, default);
        }

        var id = IntroAnchorBytes.ToArray();
        var url = "/imported/"u8.ToArray();
        AutorefsRegistry.RegisterOwnedReference(registry, id, url);
        var replacement = "/replacement/"u8.ToArray();
        AutorefsRegistry.RegisterOwnedReference(registry, IntroAnchorBytes.ToArray(), replacement);

        var snapshot = registry.Snapshot();
        var found = false;
        for (var i = 0; i < snapshot.Length; i++)
        {
            var (key, value) = snapshot[i];
            if (!key.AsSpan().SequenceEqual(IntroAnchorBytes))
            {
                continue;
            }

            await Assert.That(found).IsFalse();
            await Assert.That(key).IsSameReferenceAs(id);
            await Assert.That(value).IsSameReferenceAs(replacement);
            found = true;
        }

        await Assert.That(registry.Count).IsEqualTo(initialCount + 1);
        await Assert.That(found).IsTrue();
        await Assert.That(registry.TryResolve(IntroAnchorBytes, out var resolved)).IsTrue();
        await Assert.That(resolved).IsSameReferenceAs(replacement);
    }

    /// <summary>Concurrent snapshots never throw or return uninitialized entries.</summary>
    /// <param name="cancellationToken">Cancels the concurrent scan.</param>
    /// <returns>Async test.</returns>
    /// <exception cref="InvalidDataException">A snapshot contains an incomplete reference.</exception>
    [Test]
    public async Task SnapshotIsConsistentDuringConcurrentMutation(CancellationToken cancellationToken)
    {
        const int EntryCount = 32;
        const int Attempts = 1000;
        AutorefsRegistry registry = new(EntryCount);
        var page = GuideUrl.ToArray();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mutation = Task.Run(
            () =>
            {
                started.SetResult();
                while (!stop.IsCancellationRequested)
                {
                    for (var i = 0; i < EntryCount; i++)
                    {
                        registry.Register([(byte)i], page, default);
                    }

                    registry.Clear();
                }
            },
            stop.Token);

        try
        {
            await started.Task.WaitAsync(cancellationToken);
            for (var i = 0; i < Attempts; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var snapshot = registry.Snapshot();
                for (var index = 0; index < snapshot.Length; index++)
                {
                    var (id, url) = snapshot[index];
                    if (id is not { Length: 1 } || !ReferenceEquals(url, page))
                    {
                        throw new InvalidDataException("Snapshot returned an incomplete reference.");
                    }
                }
            }
        }
        finally
        {
            await stop.CancelAsync();
            await mutation;
        }
    }

    /// <summary>Last write wins on duplicate IDs.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LastWriteWins()
    {
        AutorefsRegistry registry = new();
        registry.Register("Foo"u8, [.. "a.html"u8], "Foo"u8);
        registry.Register("Foo"u8, [.. "b.html"u8], "Foo"u8);

        await Assert.That(registry.TryResolve("Foo"u8, out var url)).IsTrue();
        await Assert.That(url.AsSpan().SequenceEqual("b.html#Foo"u8)).IsTrue();
    }

    /// <summary>All result forms use the latest fragment and retain no caller-owned ID or fragment buffer.</summary>
    /// <param name="fragment">Replacement fragment, possibly equal to the ID or empty.</param>
    /// <param name="expectedUrl">Expected composed URL.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("intro", "guide/next.html#intro")]
    [Arguments("jump", "guide/next.html#jump")]
    [Arguments("", "guide/next.html")]
    public async Task OverwriteUsesTheLatestFragment(string fragment, string expectedUrl)
    {
        AutorefsRegistry registry = new();
        byte[] idBytes = [.. IntroAnchorBytes];
        var fragmentBytes = Encoding.UTF8.GetBytes(fragment);
        registry.Register(idBytes, [.. "guide/first.html"u8], "first"u8);
        registry.Register(idBytes, [.. "guide/next.html"u8], fragmentBytes);
        idBytes.AsSpan().Clear();
        fragmentBytes.AsSpan().Clear();

        await Assert.That(registry.TryResolve(IntroAnchorBytes, out var url)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(url)).IsEqualTo(expectedUrl);
        ArrayBufferWriter<byte> writer = new();
        await Assert.That(registry.TryResolveInto(IntroAnchorBytes, writer)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(expectedUrl);
        var snapshot = registry.Snapshot();
        await Assert.That(snapshot).HasSingleItem();
        await Assert.That(snapshot[0].Id.AsSpan().SequenceEqual(IntroAnchorBytes)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(snapshot[0].Url)).IsEqualTo(expectedUrl);
    }
}
