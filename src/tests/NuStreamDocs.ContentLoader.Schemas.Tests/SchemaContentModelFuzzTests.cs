// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using CsCheck;

namespace NuStreamDocs.ContentLoader.Schemas.Tests;

/// <summary>Checks generated JSON Schema, GraphQL SDL, and AsyncAPI reference pages against their input models.</summary>
public class SchemaContentModelFuzzTests
{
    /// <summary>Number of generated documents per schema format.</summary>
    private const int Samples = 80;

    /// <summary>Namespace-safe words usable in generated schema and channel identifiers.</summary>
    private const int MaxWordLength = 14;

    /// <summary>Title used only when the source has none.</summary>
    private const string FallbackTitle = "fallback";

    /// <summary>Equivalent JSON and YAML retain the same property requirements, default, and definition.</summary>
    /// <param name="cancellationToken">Cancellation for generated cases.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task JsonSchemaAndYamlRenderTheSamePropertyModel(CancellationToken cancellationToken)
    {
        const int MaxDefault = 5_000;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        await Gen.Select(labels, Gen.Int[0, MaxDefault], Gen.Bool).SampleAsync(
            async (label, defaultValue, required) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var value = defaultValue.ToString(CultureInfo.InvariantCulture);
                var title = $"Settings {label}";
                var field = $"count_{label}";
                var requiredJson = required ? $"\"{field}\"" : string.Empty;
                var json = $$"""
                    {"title":"{{title}}","properties":{"{{field}}":{"type":"integer","default":{{value}},"description":"Value|{{label}}"} },
                     "required":[{{requiredJson}}],"$defs":{"details":{"type":"string"} } }
                    """;
                var yaml = BuildSchemaYaml(title, field, value, label, required);
                JsonSchemaContentLoader jsonLoader = new(Encoding.UTF8.GetBytes(json), FallbackTitle, "reference");
                JsonSchemaContentLoader yamlLoader = new(Encoding.UTF8.GetBytes(yaml), FallbackTitle, "reference");
                var jsonPages = await jsonLoader.LoadAsync(new(default), cancellationToken);
                var yamlPages = await yamlLoader.LoadAsync(new(default), cancellationToken);
                await Assert.That(jsonPages).HasSingleItem();
                await Assert.That(yamlPages).HasSingleItem();
                await Assert.That(jsonPages[0].RelativePath.Value).IsEqualTo($"reference/settings-{label}.md");
                await Assert.That(yamlPages[0].RelativePath).IsEqualTo(jsonPages[0].RelativePath);
                var markdown = Encoding.UTF8.GetString(jsonPages[0].MarkdownBytes);
                await Assert.That(Encoding.UTF8.GetString(yamlPages[0].MarkdownBytes)).IsEqualTo(markdown);
                var requiredCell = required ? "**Yes**" : "No";
                await Assert.That(markdown).Contains($"| `{field}` | `integer` | {requiredCell} | `{value}` | Value\\|{label} |");
                await Assert.That(markdown).Contains("## `details`\n\n**Type:** `string`");
            },
            iter: Samples);
    }

    /// <summary>GraphQL declarations preserve type shape, member order, and descriptions.</summary>
    /// <param name="cancellationToken">Cancellation for generated cases.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task GraphQlFieldsAndEnumsRetainTheDeclaredModel(CancellationToken cancellationToken)
    {
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        var kinds = Gen.OneOf("type", "interface", "input");
        var types = Gen.OneOf("String", "ID!", "[Int!]!");
        await Gen.Select(labels, kinds, types, Gen.Bool).SampleAsync(
            async (label, kind, memberType, reverse) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var typeName = $"Model_{label}";
                var first = reverse ? "second" : "first";
                var other = reverse ? "first" : "second";
                var source = $$"""
                    # ignored lexical comment
                    {{kind}} {{typeName}} {
                      "Value | {{label}}"
                      {{first}}: {{memberType}}
                      {{other}}: Boolean!
                    }
                    enum Status_{{label}} {
                      OPEN
                      CLOSED
                    }
                    """;
                GraphQlSchemaContentLoader loader = new(Encoding.UTF8.GetBytes(source), $"Schema {label}", "types");
                var pages = await loader.LoadAsync(new(default), cancellationToken);
                await Assert.That(pages).HasSingleItem();
                await Assert.That(pages[0].RelativePath.Value).IsEqualTo($"types/schema-{label}.md");
                var markdown = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
                await Assert.That(markdown).Contains($"## `{typeName}` ({kind})");
                await Assert.That(markdown).Contains($"| `{first}` | `{memberType}` | Value \\| {label} |\n| `{other}` | `Boolean!` |  |");
                await Assert.That(markdown).Contains($"## `Status_{label}` (enum)");
                await Assert.That(markdown).Contains("| `OPEN` |  |\n| `CLOSED` |  |");
            },
            iter: Samples);
    }

    /// <summary>AsyncAPI 2 channel directions and AsyncAPI 3 operations retain their distinct meanings.</summary>
    /// <param name="cancellationToken">Cancellation for generated cases.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task AsyncApiChannelsAndOperationsRetainTheVersionedModel(CancellationToken cancellationToken)
    {
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        await Gen.Select(labels, Gen.Bool, Gen.Bool).SampleAsync(
            async (label, modern, sending) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var channel = $"events_{label}";
                var action = sending ? "send" : "receive";
                var direction = sending ? "publish" : "subscribe";
                var address = $"topics/{label}";
                var member = modern ? $"\"address\":\"{address}\"" : $"\"{direction}\":{{}}";
                var ops = modern ? $$""", "operations":{"op_{{label}}":{"action":"{{action}}","summary":"Work|{{label}}"} }""" : string.Empty;
                var version = modern ? "3.0.0" : "2.6.0";
                var source = $$"""
                    {"asyncapi":"{{version}}","info":{"title":"Events {{label}}","version":"{{version}}"},
                     "channels":{"{{channel}}":{ {{member}}, "description":"Channel|{{label}}" } }{{ops}} }
                    """;
                AsyncApiContentLoader loader = new(Encoding.UTF8.GetBytes(source), FallbackTitle, "api");
                var pages = await loader.LoadAsync(new(default), cancellationToken);
                await Assert.That(pages).HasSingleItem();
                await Assert.That(pages[0].RelativePath.Value).IsEqualTo($"api/events-{label}.md");
                var markdown = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
                var mode = modern ? "channel" : direction;
                await Assert.That(markdown).Contains($"| `{channel}` | `{(modern ? address : channel)}` | `{mode}` | Channel\\|{label} |");
                if (modern)
                {
                    await Assert.That(markdown).Contains($"| `op_{label}` | `{action}` | Work\\|{label} |");
                }
                else
                {
                    await Assert.That(markdown).DoesNotContain("## Operations");
                }
            },
            iter: Samples);
    }

    /// <summary>Builds the equivalent YAML representation of the generated schema model.</summary>
    /// <param name="title">Page title.</param>
    /// <param name="field">Property name.</param>
    /// <param name="value">Invariant numeric default.</param>
    /// <param name="label">Value description fragment.</param>
    /// <param name="required">Whether the field is required.</param>
    /// <returns>YAML schema source.</returns>
    private static string BuildSchemaYaml(string title, string field, string value, string label, bool required)
    {
        var requirement = required ? $"required:\n  - {field}\n" : string.Empty;
        return $"""
            title: {title}
            properties:
              {field}:
                type: integer
                default: {value}
                description: 'Value|{label}'
            {requirement}$defs:
              details:
                type: string
            """;
    }
}
