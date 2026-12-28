using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace StructureOfArraysGenerator.Core;

public readonly struct StructMetadata
{
    public string Name { get; }
    public string Namespace { get; }
    public bool GenerateNativeContainer { get; }
    public bool SafetyHandlePerArray { get; }
    public ImmutableArray<FieldMetadata> Fields { get; }
    public ImmutableArray<BitFlagMetadata> Flags { get; }
    public ImmutableArray<UniformAccessorMetadata> Accessors { get; }

    /// <summary>
    /// The struct in the source, for error messages.
    /// </summary>
    public string SourceName { get; }
    public Location Location { get; }

    /// <summary>
    /// Why there is no container for this struct. Empty if there is one.
    /// </summary>
    public ImmutableArray<Diagnostic> Errors { get; }

    public StructMetadata(string name, string @namespace, bool generateNativeContainer, bool safetyHandlePerArray,
        ImmutableArray<FieldMetadata> fields, ImmutableArray<BitFlagMetadata> flags, ImmutableArray<UniformAccessorMetadata> accessors,
        string sourceName, Location location, ImmutableArray<Diagnostic> errors)
    {
        Name = name;
        Namespace = @namespace;
        GenerateNativeContainer = generateNativeContainer;
        SafetyHandlePerArray = safetyHandlePerArray;
        Fields = fields;
        Flags = flags;
        Accessors = accessors;
        SourceName = sourceName;
        Location = location;
        Errors = errors;
    }

    public bool IsEmpty => Fields.IsDefaultOrEmpty && Flags.IsDefaultOrEmpty;
    public string UnsafeName => "Unsafe" + Name;
    public string NativeName => "Native" + Name;
    public string FullName => Qualify(Name);

    /// <summary>
    /// The namespace is part of the file name: containers in different namespaces may share a name.
    /// </summary>
    public string UnsafeFileName => Qualify(UnsafeName).Replace("@", string.Empty);
    public string NativeFileName => Qualify(NativeName).Replace("@", string.Empty);

    public string Qualify(string name) => string.IsNullOrEmpty(Namespace) ? name : $"{Namespace}.{name}";
}
