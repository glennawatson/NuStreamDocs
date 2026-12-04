// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Tests;

/// <summary>End-to-end tests for the front-matter <c>Order:</c> integer reader.</summary>
public class FrontmatterOrderReaderTests
{
    /// <summary>Capitalized Order used by the test cases.</summary>
    private const int CapitalizedOrder = 7;

    /// <summary>Lowercase Order used by the test cases.</summary>
    private const int LowercaseOrder = 3;

    /// <summary>Negative Order Magnitude used by the test cases.</summary>
    private const int NegativeOrderMagnitude = 2;

    /// <summary>Capitalised <c>Order:</c> (Statiq convention) parses cleanly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsCapitalisedOrder()
    {
        using var fixture = await TempFile.WriteAsync("---\nOrder: 7\n---\n# Body\n");
        await Assert.That(FrontmatterOrderReader.TryRead(fixture.Path, out var order) && order == CapitalizedOrder).IsTrue();
    }

    /// <summary>Lower-case <c>order:</c> is honoured as a fallback.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsLowerCaseOrder()
    {
        using var fixture = await TempFile.WriteAsync("---\norder: 3\n---\n# Body\n");
        await Assert.That(FrontmatterOrderReader.TryRead(fixture.Path, out var order) && order == LowercaseOrder).IsTrue();
    }

    /// <summary>Negative integers are accepted (so an item can sort above the default zero).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsNegativeOrder()
    {
        using var fixture = await TempFile.WriteAsync("---\nOrder: -2\n---\n# Body\n");
        await Assert.That(FrontmatterOrderReader.TryRead(fixture.Path, out var order) && order == -NegativeOrderMagnitude).IsTrue();
    }

    /// <summary>Ordering accepts the minimum signed 32-bit value.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadsMinimumOrder()
    {
        using var fixture = await TempFile.WriteAsync("---\nOrder: -2147483648\n---\n# Body\n");

        await Assert.That(FrontmatterOrderReader.TryRead(fixture.Path, out var order)).IsTrue();
        await Assert.That(order).IsEqualTo(int.MinValue);
    }

    /// <summary>Invalid or out-of-range scalar bytes do not produce a value.</summary>
    /// <param name="scalar">Candidate scalar text.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("+")]
    [Arguments("-")]
    [Arguments("10:")]
    [Arguments("10\0")]
    [Arguments("2147483648")]
    [Arguments("-2147483649")]
    public async Task InvalidIntClearsResult(string scalar)
    {
        await Assert.That(Utf8IntParser.TryParseInt(Encoding.UTF8.GetBytes(scalar), out var value)).IsFalse();
        await Assert.That(value).IsEqualTo(0);
    }

    /// <summary>Valid signed decimal scalars round-trip through the UTF-8 parser.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SignedOrdersRoundTrip() =>
        Gen.Select(Gen.Int, Gen.Bool, Gen.Int[0, 4]).Sample(
            static sample =>
            {
                var (value, explicitSign, zeros) = sample;
                var positiveSign = explicitSign ? "+" : string.Empty;
                var sign = value < 0 ? "-" : positiveSign;
                var magnitude = Math.Abs((long)value).ToString(CultureInfo.InvariantCulture);
                var text = $"{sign}{new string('0', zeros)}{magnitude}";
                return Utf8IntParser.TryParseInt(Encoding.UTF8.GetBytes(text), out var actual) && actual == value;
            },
            iter: 256);

    /// <summary>Pages without an <c>Order:</c> key short-circuit to false.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReturnsFalseWhenAbsent()
    {
        using var fixture = await TempFile.WriteAsync("---\ntitle: Hello\n---\n# Body\n");
        await Assert.That(FrontmatterOrderReader.TryRead(fixture.Path, out _)).IsFalse();
    }

    /// <summary>Non-integer scalars (e.g. quoted strings) are rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReturnsFalseForNonInteger()
    {
        using var fixture = await TempFile.WriteAsync("---\nOrder: not-a-number\n---\n# Body\n");
        await Assert.That(FrontmatterOrderReader.TryRead(fixture.Path, out _)).IsFalse();
    }

    /// <summary>Missing files return false without throwing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReturnsFalseForMissingFile()
    {
        var missing = Path.Combine(
            Path.GetTempPath(),
            $"smkd-nofile-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        await Assert.That(FrontmatterOrderReader.TryRead((FilePath)missing, out _)).IsFalse();
    }

    /// <summary>Empty paths short-circuit to false.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReturnsFalseForEmptyPath() =>
        await Assert.That(FrontmatterOrderReader.TryRead((FilePath)string.Empty, out _)).IsFalse();

    /// <summary>Disposable temp file using a no-BOM UTF-8 encoder so the YAML opener probe matches.</summary>
    private sealed class TempFile : IDisposable
    {
        /// <summary>UTF-8 encoder that does NOT prepend a byte-order mark.</summary>
        private static readonly UTF8Encoding NoBom = new(false);

        /// <summary>Initializes a new instance of the <see cref="TempFile"/> class.</summary>
        /// <param name="path">Absolute path to the file.</param>
        private TempFile(string path) => Path = path;

        /// <summary>Gets the absolute path to the file.</summary>
        public string Path { get; }

        /// <summary>Writes <paramref name="contents"/> to a fresh temp file (no BOM) and returns a fixture wrapping it.</summary>
        /// <param name="contents">UTF-8 contents.</param>
        /// <returns>The fixture; caller disposes.</returns>
        public static async Task<TempFile> WriteAsync(string contents)
        {
            var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "smkd-order-tests");
            _ = Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, $"{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}.md");
            await File.WriteAllTextAsync(path, contents, NoBom).ConfigureAwait(false);
            return new(path);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                if (File.Exists(Path))
                {
                    File.Delete(Path);
                }
            }
            catch (IOException)
            {
                // best-effort cleanup
            }
        }
    }
}
