// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using System.Text.Json;

namespace NuStreamDocs.Config.MkDocs.Tests;

/// <summary>Branch-coverage tests for YamlToJson.</summary>
public class YamlToJsonBranchTests
{
    /// <summary>Depth greater than the decoder's initial container capacity.</summary>
    private const int NestedContainerCount = 24;

    /// <summary>Number of spaces per nested mapping.</summary>
    private const int IndentStep = 2;

    /// <summary>Empty input produces an empty JSON object.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyEmptyObject() => await Assert.That(Convert(""u8)).IsEqualTo("{}");

    /// <summary>Numeric-looking values are emitted as strings (mkdocs YAML stays string-typed).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NumericValuesStayStrings() =>
        await Assert.That(Convert("count: 42\nzero: 0\n"u8)).Contains("\"count\":\"42\"");

    /// <summary>Single-quoted strings are unquoted.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SingleQuotedString() =>
        await Assert.That(Convert("k: 'hi'\n"u8)).IsEqualTo("{\"k\":\"hi\"}");

    /// <summary>Mixed CRLF line endings parse correctly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CrlfLineEndings() =>
        await Assert.That(Convert("a: 1\r\nb: 2\r\n"u8)).Contains("\"b\":\"2\"");

    /// <summary>Async streaming variant produces identical output.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AsyncStream()
    {
        ArrayBufferWriter<byte> buffer = new();
        await using Utf8JsonWriter writer = new(buffer);
        byte[] input = [.. "a: 1\nb: 2\n"u8];
        await using var stream = new MemoryStream(input);
        await YamlToJson.ConvertAsync(stream, writer, CancellationToken.None);
        await writer.FlushAsync();
        var json = Encoding.UTF8.GetString(buffer.WrittenSpan);
        await Assert.That(json).Contains("\"a\":\"1\"");
    }

    /// <summary>Empty mapping value opens an empty sub-object.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyMappingValue() =>
        await Assert.That(Convert("k:\n"u8)).IsEqualTo("{\"k\":{}}");

    /// <summary>Indentation deeper than the existing level opens a sub-object.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DeepNesting()
    {
        var json = Convert("a:\n  b:\n    c: 1\n"u8);
        await Assert.That(json).Contains("\"a\":{\"b\":{");
    }

    /// <summary>A deeper sequence under an empty item becomes a nested array.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task NestedSequenceAndCommentOnlyItem() =>
        await Assert.That(Convert("nav:\n  -\n    -\tintro.md\n    - # no path\n"u8))
            .IsEqualTo("""{"nav":[["intro.md",null]]}""");

    /// <summary>Only documents that start with a mapping can be used as site config.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RootSequenceIsNotASiteConfig() =>
        await Assert.That(static () => Convert("- intro.md"u8)).Throws<InvalidOperationException>();

    /// <summary>Blank lines, indented comments and unsupported lines leave ordinary properties intact.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task NonMappingLinesDoNotAlterProperties() =>
        await Assert.That(Convert("\t \n\t# comment\nignored line\nsite_name: retained"u8))
            .IsEqualTo("""{"site_name":"retained"}""");

    /// <summary>Separators inside both kinds of quoted keys remain part of the names.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task QuotedKeysKeepColonsAndOtherQuoteCharacters()
    {
        var input = """
            "first: 'quoted'": true
            'second: "quoted"': false
            -unrelated: value
            """u8;
        using var output = JsonDocument.Parse(Convert(input));
        var root = output.RootElement;

        await Assert.That(root.GetProperty("first: 'quoted'").GetBoolean()).IsTrue();
        await Assert.That(root.GetProperty("second: \"quoted\"").GetBoolean()).IsFalse();
        await Assert.That(root.GetProperty("-unrelated").GetString()).IsEqualTo("value");
    }

    /// <summary>Nested mappings can grow beyond the decoder's first rented stack.</summary>
    /// <param name="streaming">Whether to use the streaming reader.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DeepMappingsPreserveEveryContainer(bool streaming, CancellationToken cancellationToken)
    {
        const string Key = "nested";
        const string Value = "retained";
        var text = new StringBuilder();
        for (var index = 0; index < NestedContainerCount; index++)
        {
            _ = text.Append(' ', index * IndentStep).Append(Key).AppendLine(":");
        }

        _ = text.Append(' ', NestedContainerCount * IndentStep).Append("leaf: ").Append(Value);
        var input = Encoding.UTF8.GetBytes(text.ToString());
        var output = new ArrayBufferWriter<byte>();
        await using (var writer = new Utf8JsonWriter(output))
        {
            if (streaming)
            {
                await using var stream = new MemoryStream(input);
                await YamlToJson.ConvertAsync(stream, writer, cancellationToken);
            }
            else
            {
                YamlToJson.Convert(input, writer);
            }
        }

        using var document = JsonDocument.Parse(output.WrittenMemory);
        var element = document.RootElement;
        for (var index = 0; index < NestedContainerCount; index++)
        {
            element = element.GetProperty(Key);
        }

        await Assert.That(element.GetProperty("leaf").GetString()).IsEqualTo(Value);
    }

    /// <summary>Helper that runs the synchronous Convert and decodes the JSON.</summary>
    /// <param name="yaml">UTF-8 YAML.</param>
    /// <returns>JSON string.</returns>
    private static string Convert(ReadOnlySpan<byte> yaml)
    {
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            YamlToJson.Convert(yaml, writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
