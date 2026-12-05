// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using SourceDocParser;
using SourceDocParser.Model;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Coverage for CompositeAssemblySource and LocalAssemblySource ctors and DiscoverAsync.</summary>
public class AssemblySourceCoverageTests
{
    /// <summary>Framework emitted by the first source.</summary>
    private const string FirstFramework = "net10.0";

    /// <summary>Framework emitted by the second source.</summary>
    private const string SecondFramework = "net11.0";

    /// <summary>Number of groups expected from the combined sources.</summary>
    private const int CombinedSourceCount = 2;

    /// <summary>Composite over an empty source array yields no groups.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CompositeEmpty()
    {
        using CompositeAssemblySource composite = new([]);
        var count = 0;
        await foreach (var g in composite.DiscoverAsync())
        {
            count++;
        }

        await Assert.That(count).IsEqualTo(0);
    }

    /// <summary>Composite over a single empty source streams nothing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CompositeForwardsEmpty()
    {
        using CompositeAssemblySource composite = new([new EmptySource()]);
        var count = 0;
        await foreach (var g in composite.DiscoverAsync())
        {
            count++;
        }

        await Assert.That(count).IsEqualTo(0);
    }

    /// <summary>Resumes discovery when a source yields after an asynchronous wait.</summary>
    /// <param name="cancellationToken">Token that cancels discovery.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CompositeDiscovery_SuspendedSource_ResumesConsumer(CancellationToken cancellationToken)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var composite = new CompositeAssemblySource([new SingleGroupSource(ready.Task)]);
        await using var groups = composite.DiscoverAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

        var move = groups.MoveNextAsync().AsTask();
        var wasPending = !move.IsCompleted;
        ready.SetResult();

        var yieldedGroup = await move;
        await Assert.That(wasPending).IsTrue();
        await Assert.That(yieldedGroup).IsTrue();
        await Assert.That(groups.Current.Tfm).IsEqualTo(SecondFramework);
        await Assert.That(await groups.MoveNextAsync()).IsFalse();
    }

    /// <summary>Forwards both sources in input order and disposes sources that own resources.</summary>
    /// <param name="stopEarly">Whether to stop discovery after the first available group.</param>
    /// <param name="cancellationToken">Token that cancels discovery.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CompositeDiscovery_ForwardsGroupsAndDisposesOwnedSource(bool stopEarly, CancellationToken cancellationToken)
    {
        var disposable = new SingleGroupSource();
        using var discovery = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var enumeration = new CancellationTokenSource();
        List<string> frameworks = [];
        using (var composite = new CompositeAssemblySource([new LocalAssemblySource(FirstFramework, [], []), disposable]))
        {
            await foreach (var group in composite.DiscoverAsync(discovery.Token).WithCancellation(enumeration.Token))
            {
                frameworks.Add(group.Tfm);
                if (stopEarly)
                {
                    break;
                }
            }

            await Assert.That(disposable.IsDisposed).IsFalse();
        }

        await Assert.That(frameworks).Count().IsEqualTo(stopEarly ? 1 : CombinedSourceCount);
        await Assert.That(frameworks[0]).IsEqualTo(FirstFramework);
        if (!stopEarly)
        {
            await Assert.That(frameworks[1]).IsEqualTo(SecondFramework);
        }

        await Assert.That(disposable.IsDisposed).IsTrue();
    }

    /// <summary>Cancellation before enumeration reaches the composite with either one or two tokens.</summary>
    /// <param name="useSeparateToken">Whether the consumer supplies its own cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CompositeDiscovery_CanceledEnumeration_StopsBeforeYield(bool useSeparateToken)
    {
        using var discovery = new CancellationTokenSource();
        using var enumeration = new CancellationTokenSource();
        using var composite = new CompositeAssemblySource([new LocalAssemblySource(FirstFramework, [], [])]);
        await discovery.CancelAsync();

        var consumerToken = useSeparateToken ? enumeration.Token : discovery.Token;
        await using var groups = composite.DiscoverAsync(discovery.Token).GetAsyncEnumerator(consumerToken);

        await Assert.That(async () => await groups.MoveNextAsync()).Throws<OperationCanceledException>();
    }

    /// <summary>LocalAssemblySource constructed with no DLLs yields nothing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LocalEmpty()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"smkd-las-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(dir);
        try
        {
            LocalAssemblySource local = new(FirstFramework, [], [dir]);
            var count = 0;
            await foreach (var g in local.DiscoverAsync())
            {
                count++;
            }

            await Assert.That(count).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>AssemblySourceFactory.Create returns the underlying source for a single CustomInput.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FactoryCreateSingle()
    {
        EmptySource src = new();
        var resolved = AssemblySourceFactory.Create([new CustomInput(src)], NullLogger.Instance);
        await Assert.That(resolved).IsEqualTo(src);
    }

    /// <summary>AssemblySourceFactory.Create wraps multiple inputs in a CompositeAssemblySource.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FactoryCreateComposite()
    {
        var resolved = AssemblySourceFactory.Create(
            [new CustomInput(new EmptySource()), new CustomInput(new EmptySource())],
            NullLogger.Instance);
        await Assert.That(resolved).IsTypeOf<CompositeAssemblySource>();
    }

    /// <summary>Stub IAssemblySource that yields no groups.</summary>
    private sealed class EmptySource : IAssemblySource
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IAsyncEnumerable<AssemblyGroup> DiscoverAsync() => DiscoverAsync(CancellationToken.None);

        /// <inheritdoc/>
        public async IAsyncEnumerable<AssemblyGroup> DiscoverAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            yield break;
        }
    }

    /// <summary>Returns one framework group and records disposal.</summary>
    /// <param name="ready">Optional signal that controls when discovery can yield.</param>
    private sealed class SingleGroupSource(Task? ready = null) : IAssemblySource, IDisposable
    {
        /// <summary>Completes before the group can be yielded.</summary>
        private readonly Task _ready = ready ?? Task.CompletedTask;

        /// <summary>Gets a value indicating whether the source was disposed.</summary>
        public bool IsDisposed { get; private set; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IAsyncEnumerable<AssemblyGroup> DiscoverAsync() => DiscoverAsync(CancellationToken.None);

        /// <inheritdoc/>
        public async IAsyncEnumerable<AssemblyGroup> DiscoverAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _ready.WaitAsync(cancellationToken).ConfigureAwait(false);
            yield return new AssemblyGroup(SecondFramework, [], []);
        }

        /// <inheritdoc/>
        public void Dispose() => IsDisposed = true;
    }
}
