// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

#:property TargetFramework=net11.0

using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;

var errors = Console.Error;

if (args.Length < 2)
{
    await errors.WriteLineAsync("Usage: InventoryAllocationSites OUTPUT.json ASSEMBLY.dll [ASSEMBLY.dll ...]");
    return 1;
}

using var stop = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

var token = stop.Token;

Dictionary<ushort, OpCode> opcodes = [];

foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
{
    if (field.GetValue(null) is OpCode code)
    {
        opcodes.Add(unchecked((ushort)code.Value), code);
    }
}

try
{
    var assemblies = new JsonArray();
    var modules = new HashSet<Guid>();
    for (var fileIndex = 1; fileIndex < args.Length; fileIndex++)
    {
        var path = args[fileIndex];
        await using var input = File.OpenRead(path);
        using var pe = new PEReader(input);
        var metadata = pe.GetMetadataReader();
        var module = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
        if (!modules.Add(module))
        {
            throw new InvalidDataException($"Duplicate module: {path}");
        }

        var methods = new JsonArray();
        foreach (var handle in metadata.MethodDefinitions)
        {
            token.ThrowIfCancellationRequested();
            var method = metadata.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0 || ((int)method.ImplAttributes & (int)MethodImplAttributes.CodeTypeMask) != (int)MethodImplAttributes.IL)
            {
                continue;
            }

            var sites = new JsonArray();
            var reader = pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
            while (reader.RemainingBytes != 0)
            {
                var offset = reader.Offset;
                ushort value = reader.ReadByte();
                if (value == 0xfe)
                {
                    value = (ushort)(0xfe00 | reader.ReadByte());
                }

                if (!opcodes.TryGetValue(value, out var opcode))
                {
                    throw new BadImageFormatException($"Unknown opcode at IL_{offset:x4} in {path}.");
                }

                if (opcode == OpCodes.Newobj || opcode == OpCodes.Newarr || opcode == OpCodes.Box)
                {
                    var operand = reader.ReadInt32();
                    var operandName = OperandName(metadata, MetadataTokens.EntityHandle(operand));
                    sites.Add((JsonNode)new JsonObject { ["ilOffset"] = offset, [nameof(opcode)] = opcode.Name, ["operandToken"] = operand, [nameof(operandName)] = operandName });
                    continue;
                }

                var size = opcode.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => sizeof(ushort),
                    OperandType.InlineI8 or OperandType.InlineR => sizeof(long),
                    OperandType.InlineSwitch => checked(sizeof(int) * reader.ReadInt32()),
                    OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineI
                        or OperandType.InlineMethod or OperandType.InlineSig or OperandType.InlineString
                        or OperandType.InlineTok or OperandType.InlineType or OperandType.ShortInlineR => sizeof(int),
                    _ => throw new BadImageFormatException($"Unknown operand type: {opcode.OperandType}")
                };
                if ((uint)size > reader.RemainingBytes)
                {
                    throw new BadImageFormatException($"Truncated operand at IL_{offset:x4} in {path}.");
                }

                reader.Offset += size;
            }

            methods.Add((JsonNode)new JsonObject { ["methodToken"] = MetadataTokens.GetToken(handle), ["qualifiedMethod"] = OperandName(metadata, handle), [nameof(sites)] = sites });
        }

        assemblies.Add((JsonNode)new JsonObject { ["assembly"] = metadata.GetString(metadata.GetAssemblyDefinition().Name), ["moduleVersionId"] = module, [nameof(methods)] = methods });
    }

    var destination = Path.GetFullPath(args[0]);
    var temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
    try
    {
        await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        await using (var writer = new Utf8JsonWriter(output, new() { Indented = true }))
        {
            assemblies.WriteTo(writer);
            await writer.FlushAsync(token);
        }

        File.Move(temporary, destination);
    }
    finally
    {
        File.Delete(temporary);
    }

    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidDataException)
{
    await errors.WriteLineAsync(error.Message);
    return 1;
}

static string OperandName(MetadataReader metadata, EntityHandle handle)
{
    switch (handle.Kind)
    {
        case HandleKind.TypeDefinition:
        {
            var type = metadata.GetTypeDefinition((TypeDefinitionHandle)handle);
            var parent = type.GetDeclaringType();
            var name = metadata.GetString(type.Name);
            if (!parent.IsNil)
            {
                return $"{OperandName(metadata, parent)}+{name}";
            }

            return type.Namespace.IsNil ? name : $"{metadata.GetString(type.Namespace)}.{name}";
        }

        case HandleKind.TypeReference:
        {
            var reference = metadata.GetTypeReference((TypeReferenceHandle)handle);
            var referenceName = metadata.GetString(reference.Name);
            if (reference.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                return $"{OperandName(metadata, reference.ResolutionScope)}+{referenceName}";
            }

            return reference.Namespace.IsNil ? referenceName : $"{metadata.GetString(reference.Namespace)}.{referenceName}";
        }

        case HandleKind.MethodDefinition:
        {
            var method = metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
            return $"{OperandName(metadata, method.GetDeclaringType())}.{metadata.GetString(method.Name)}";
        }

        case HandleKind.MemberReference:
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)handle);
            return $"{OperandName(metadata, member.Parent)}.{metadata.GetString(member.Name)}";
        }

        default:
        {
            return $"{handle.Kind} 0x{MetadataTokens.GetToken(handle):x8}";
        }
    }
}
