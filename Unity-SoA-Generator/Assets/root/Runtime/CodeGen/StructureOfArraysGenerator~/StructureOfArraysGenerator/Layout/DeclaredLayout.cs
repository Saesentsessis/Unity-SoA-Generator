using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;

namespace StructureOfArraysGenerator.Layout;

/// <summary>
/// What a struct declares about its layout: the StructLayout and FieldOffset attributes. For structs of other
/// assemblies Roslyn doesn't expose them, so they are read from the assembly's metadata.
/// </summary>
internal readonly struct DeclaredLayout
{
    private readonly MetadataReader? _reader;

    public bool IsKnown { get; }
    public LayoutKind Kind { get; }
    public int Pack { get; }
    public int Size { get; }

    private DeclaredLayout(LayoutKind kind, int pack, int size, MetadataReader? reader = null)
    {
        IsKnown = true;
        Kind = kind;
        Pack = pack;
        Size = size;
        _reader = reader;
    }

    public static DeclaredLayout Of(INamedTypeSymbol type, Compilation compilation)
    {
        return type.DeclaringSyntaxReferences.IsEmpty ? FromMetadata(type, compilation) : FromSource(type);
    }

    /// <summary>
    /// The field's offset in a struct with an explicit layout, negative if it can't be read.
    /// </summary>
    public int GetExplicitOffset(IFieldSymbol field)
    {
        if (_reader != null)
            return _reader.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.EntityHandle(field.OriginalDefinition.MetadataToken)).GetOffset();

        var attribute = field.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == nameof(FieldOffsetAttribute));

        return attribute is { ConstructorArguments.Length: 1 } && attribute.ConstructorArguments[0].Value is int offset ? offset : -1;
    }

    private static DeclaredLayout FromSource(INamedTypeSymbol type)
    {
        // C# structs are sequential with natural alignment by default
        var attribute = type.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == nameof(StructLayoutAttribute));

        if (attribute == null || attribute.ConstructorArguments.Length == 0)
            return new DeclaredLayout(LayoutKind.Sequential, 0, 0);

        var kind = attribute.ConstructorArguments[0].Value switch
        {
            int value => (LayoutKind)value,
            short value => (LayoutKind)value,
            _ => LayoutKind.Sequential
        };

        return new DeclaredLayout(kind, NamedArgument(attribute, "Pack"), NamedArgument(attribute, "Size"));
    }

    private static DeclaredLayout FromMetadata(INamedTypeSymbol type, Compilation compilation)
    {
        if (compilation.GetMetadataReference(type.ContainingAssembly) is not PortableExecutableReference reference
            || reference.GetMetadata() is not AssemblyMetadata assembly || assembly.GetModules().Length != 1)
            return default;

        var reader = assembly.GetModules()[0].GetMetadataReader();
        var definition = reader.GetTypeDefinition((TypeDefinitionHandle)MetadataTokens.EntityHandle(type.OriginalDefinition.MetadataToken));
        var layout = definition.GetLayout();

        var kind = (definition.Attributes & TypeAttributes.LayoutMask) switch
        {
            TypeAttributes.SequentialLayout => LayoutKind.Sequential,
            TypeAttributes.ExplicitLayout => LayoutKind.Explicit,
            _ => LayoutKind.Auto
        };

        return new DeclaredLayout(kind, layout.PackingSize, layout.Size, reader);
    }

    private static int NamedArgument(AttributeData attribute, string name)
    {
        return attribute.NamedArguments.FirstOrDefault(pair => pair.Key == name).Value.Value is int value ? value : 0;
    }
}
