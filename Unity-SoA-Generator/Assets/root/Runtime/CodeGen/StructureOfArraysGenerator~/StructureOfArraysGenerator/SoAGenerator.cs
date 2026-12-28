using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Immutable;
using System.Text;
using StructureOfArraysGenerator.Core;
using StructureOfArraysGenerator.Layout;

namespace StructureOfArraysGenerator;

[Generator]
public class SoAGenerator : IIncrementalGenerator
{   
    private const string GenerateSoAAttributeName = "GenerateSoAAttribute";
    private const string GenerateSoAAttributeShortName = "GenerateSoA";
    
    private const string OverrideNamePropertyName = "StructName";
    private const string OverrideNamespacePropertyName = "StructNamespace";
    private const string GenerateNativeContainerPropertyName = "GenerateNativeContainer";
    private const string SafetyHandlePerArrayPropertyName = "SafetyHandlePerArray";
    
    private const string GenerateSoAUniformAccessorAttributeName = "GenerateSoAUniformAccessorAttribute";
    private const string GenerateSoAUniformAccessorAttributeShortName = "GenerateSoAUniformAccessor";
    
    private const string ContainerSafetyName = "__containerSafety";

    private static readonly ImmutableArray<string> SharedMemberNames = ImmutableArray.Create(
        "DataPtr", "Capacity", "Allocator", "IsCreated", "ByteSize", "SetCapacity", "Dispose", "Equals", "GetHashCode", "GetType", "ToString");

    private static readonly ImmutableArray<string> UnsafeMemberNames = SharedMemberNames.AddRange(new[]
    {
        "MaxCapacity", "ElementSize", "PaddingPerElement", "FlagCount", "Alignment", "GetRequiredByteSize", "ConvertExistingDataToSoA",
        "ResizeExact", "Create"
    });

    private static readonly ImmutableArray<string> NativeMemberNames = SharedMemberNames.AddRange(new[]
    {
        "FreeMemory", "DisposeJob", "SafetyHandles", "SafetyHandleCount", "m_Safety", "s_staticSafetyId", "_safety", "_containerPtr"
    });

    private static readonly SymbolDisplayFormat TypeFormat = new SymbolDisplayFormat(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted, // Removes 'global::'
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: 
        SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | 
        SymbolDisplayMiscellaneousOptions.UseSpecialTypes
    );

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var structDeclarations = context.SyntaxProvider.CreateSyntaxProvider(
            predicate: static (node, _) => IsSyntaxTargetForGeneration(node),
            transform: static (context, _) => GetSemanticTargetForGeneration(context)
        ).Where(static m => m is not null).Select((m, _) => m!.Value);
        
        // All structs at once: names have to be compared, and one repeated file name would remove every container
        context.RegisterSourceOutput(structDeclarations.Collect(), static (context, structs) => ExecuteGeneration(context, structs));
    }

    private static void ExecuteGeneration(SourceProductionContext context, ImmutableArray<StructMetadata> structs)
    {
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sameName in structs.GroupBy(metadata => metadata.FullName))
        {
            var first = sameName.First();
            var second = sameName.Skip(1).Select(metadata => (StructMetadata?)metadata).FirstOrDefault();

            foreach (var metadata in sameName)
            {
                foreach (var error in metadata.Errors)
                    context.ReportDiagnostic(error);

                if (second.HasValue)
                {
                    var other = metadata.Location == first.Location ? second.Value : first;
                    context.ReportDiagnostic(Diagnostic.Create(Errors.SameContainerName, metadata.Location, new[] { other.Location },
                        metadata.SourceName, other.SourceName, metadata.Qualify(metadata.UnsafeName)));
                }
                else if (metadata.Errors.IsEmpty)
                    GenerateContainers(context, metadata, fileNames);
            }
        }
    }

    /// <summary>
    /// File names are compared without case, type names with it.
    /// </summary>
    private static string GetFreeFileName(HashSet<string> fileNames, string name)
    {
        var result = name;

        for (int i = 2; fileNames.Add(result) == false; i++)
            result = $"{name}_{i}";

        return result + ".g.cs";
    }

    /// <summary>
    /// Fast path: Operates purely on the text/syntax.
    /// Checks if the node is a struct declaration with at least one attribute.
    /// </summary>
    private static bool IsSyntaxTargetForGeneration(SyntaxNode node)
    {
        return node is StructDeclarationSyntax { AttributeLists.Count: > 0 };
    }
    
    /// <summary>
    /// Slow path: Operates on the Semantic Model.
    /// Resolves the symbols to ensure the attribute is exactly ours.
    /// </summary>
    private static StructMetadata? GetSemanticTargetForGeneration(GeneratorSyntaxContext context)
    {
        var structDeclaration = (StructDeclarationSyntax)context.Node;

        if (context.SemanticModel.GetDeclaredSymbol(structDeclaration) is not INamedTypeSymbol structSymbol)
            return null;

        var soaAttribute = structSymbol.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass?.Name is GenerateSoAAttributeName or GenerateSoAAttributeShortName);

        // A partial struct comes by once per part with an attribute: only the part with ours counts
        if (soaAttribute?.ApplicationSyntaxReference is not { } attributeReference
            || attributeReference.SyntaxTree != structDeclaration.SyntaxTree
            || structDeclaration.Span.Contains(attributeReference.Span) == false)
            return null;

        GenerationParams generationParams = 0;

        if (ExtractConstructorArgumentOrDefault(soaAttribute.ConstructorArguments, 0, true))
            generationParams |= GenerationParams.AllowFlattening;
        
        if (ExtractConstructorArgumentOrDefault(soaAttribute.ConstructorArguments, 1, true))
            generationParams |= GenerationParams.AllowBitPacking;

        var fields = new List<FieldMetadata>();
        var flags = new List<BitFlagMetadata>();
        var accessors = new List<UniformAccessorMetadata>();
        var paramsView = new GenerationParamsView(generationParams);
        using var layoutCache = new LayoutCache(context.SemanticModel.Compilation);
        
        var name = ExtractNamedArgumentOrNull<string>(soaAttribute.NamedArguments, OverrideNamePropertyName);
        var @namespace = ExtractNamedArgumentOrNull<string>(soaAttribute.NamedArguments, OverrideNamespacePropertyName);
        var generateNativeContainer = ExtractNamedArgumentOrDefault<bool>(soaAttribute.NamedArguments, GenerateNativeContainerPropertyName);
        var safetyHandlePerArray = ExtractNamedArgumentOrDefault<bool>(soaAttribute.NamedArguments, SafetyHandlePerArrayPropertyName);

        var location = structDeclaration.Identifier.GetLocation();
        var sourceName = structSymbol.ToDisplayString(TypeFormat);
        var errors = new List<Diagnostic>();

        if (string.IsNullOrEmpty(name))
            name = structSymbol.Name + "SoA";
        
        @namespace ??= structSymbol.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : structSymbol.ContainingNamespace.ToDisplayString();

        ProcessFields(structSymbol, string.Empty, paramsView, layoutCache, generateNativeContainer, location, fields, flags, accessors, errors);

        // Larger alignments first: then every array starts aligned without gaps
        fields.Sort((a, b) => b.Alignment.CompareTo(a.Alignment));

        if (structSymbol.IsGenericType)
            errors.Add(Diagnostic.Create(Errors.GenericStruct, location, sourceName));

        foreach (var part in @namespace.Split('.').Append(name!))
            if (SyntaxFacts.IsValidIdentifier(part.TrimStart('@')) == false && part.Length + @namespace.Length > 0)
                errors.Add(Diagnostic.Create(Errors.InvalidName, location, part, sourceName));

        var result = new StructMetadata(
            name!,
            @namespace,
            generateNativeContainer,
            safetyHandlePerArray,
            fields.ToImmutableArray(),
            flags.ToImmutableArray(),
            accessors.ToImmutableArray(),
            sourceName,
            location,
            ImmutableArray<Diagnostic>.Empty
        );

        CheckNames(result, context.SemanticModel.Compilation, errors);

        return errors.Count == 0
            ? result
            : new StructMetadata(result.Name, result.Namespace, generateNativeContainer, safetyHandlePerArray, result.Fields,
                result.Flags, result.Accessors, sourceName, location, errors.ToImmutableArray());
    }

    /// <summary>
    /// Finds names the container needs that something else has already.
    /// </summary>
    private static void CheckNames(in StructMetadata metadata, Compilation compilation, List<Diagnostic> errors)
    {
        var reported = new HashSet<string>();

        CheckTypeName(metadata, metadata.UnsafeName, compilation, errors);
        CheckMemberNames(metadata, UnsafeMemberNames, field => field + "Ptr", reported, errors);

        if (metadata.GenerateNativeContainer == false)
            return;

        CheckTypeName(metadata, metadata.NativeName, compilation, errors);
        CheckMemberNames(metadata, NativeMemberNames, field => field, reported, errors);
    }

    private static void CheckTypeName(in StructMetadata metadata, string name, Compilation compilation, List<Diagnostic> errors)
    {
        var fullName = metadata.Qualify(name);

        if (compilation.Assembly.GetTypeByMetadataName(fullName.Replace("@", string.Empty)) is not { } existing)
            return;

        // The containers are partial, so that a partial struct can add members to them
        var isExtension = existing.TypeKind == TypeKind.Struct && existing.DeclaringSyntaxReferences.All(reference =>
            reference.GetSyntax() is StructDeclarationSyntax declaration && declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

        if (isExtension == false)
            errors.Add(Diagnostic.Create(Errors.NameTaken, metadata.Location, metadata.SourceName, fullName));
    }

    private static void CheckMemberNames(in StructMetadata metadata, ImmutableArray<string> containerMembers,
        Func<string, string> getArrayName, HashSet<string> reported, List<Diagnostic> errors)
    {
        var names = new HashSet<string>(containerMembers);

        foreach (var field in metadata.Fields)
            Add(getArrayName(field.Path), field.Path, metadata);

        foreach (var flag in metadata.Flags)
            Add($"{flag.Path}BitArray", flag.Path, metadata);

        foreach (var accessor in metadata.Accessors)
            Add($"Get{accessor.Name}", accessor.Name, metadata);

        void Add(string member, string field, in StructMetadata owner)
        {
            // Both containers can have the same problem
            if (names.Add(member) == false && reported.Add(member))
                errors.Add(Diagnostic.Create(Errors.MemberNameTaken, owner.Location, owner.SourceName, member, field));
        }
    }

    private static void ProcessFields(
        INamedTypeSymbol structSymbol,
        string pathPrefix,
        in GenerationParamsView parameters,
        LayoutCache layoutCache,
        bool forNativeContainer,
        Location location,
        List<FieldMetadata> fields,
        List<BitFlagMetadata> flags,
        List<UniformAccessorMetadata> accessors,
        List<Diagnostic> errors)
    {
        foreach (var field in structSymbol.GetMembers().OfType<IFieldSymbol>())
        {
            if (field.IsStatic || field.IsConst)
                continue;

            var name = GetName(field);
            var currentPath = GetPath(pathPrefix, name);

            if (parameters.AllowBitPacking && field.Type.SpecialType == SpecialType.System_Boolean)
            {
                flags.Add(new BitFlagMetadata(name, currentPath));
                continue;
            }

            if (GetProblem(field, forNativeContainer) is { } problem)
            {
                errors.Add(Diagnostic.Create(Errors.UnsupportedField, pathPrefix.Length == 0 ? field.Locations[0] : location, currentPath, problem));
                continue;
            }

            var layout = layoutCache.GetOrCreate(field.Type);

            if (parameters.AllowFlattening && layout.IsSplittable && field.Type is INamedTypeSymbol fieldType)
            {
                if (field.GetAttributes().Any(a => a.AttributeClass?.Name
                        is GenerateSoAUniformAccessorAttributeName
                        or GenerateSoAUniformAccessorAttributeShortName))
                    accessors.Add(new UniformAccessorMetadata(name, field.Type.ToDisplayString(TypeFormat),
                        BuildAccessorNodes(fieldType, currentPath, in parameters, layoutCache).ToImmutableArray()));

                // Recursively flatten
                ProcessFields(fieldType, currentPath, in parameters, layoutCache, forNativeContainer, location, fields, flags, accessors, errors);
                continue;
            }

            // Record perfectly packed struct or primitive
            fields.Add(new FieldMetadata(
                currentPath,
                field.Type.ToDisplayString(TypeFormat),
                layout.AlignedSize,
                layout.RawSize,
                layout.Alignment,
                isRuntimeSized: layout.IsExact == false,
                needsSizeCheck: layout.IsExact && field.Type is { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None }
            ));
        }
    }

    /// <summary>
    /// Why there can't be an array of the field's type, null if there can.
    /// </summary>
    private static string? GetProblem(IFieldSymbol field, bool forNativeContainer)
    {
        if (field.IsFixedSizeBuffer)
            return "a fixed buffer has no type of its own. Put it into a struct and use that as the field's type.";

        // An unknown type is the compiler's to report
        if (field.Type.TypeKind == TypeKind.Error)
            return null;

        if (field.Type.IsUnmanagedType == false)
            return $"'{field.Type.ToDisplayString(TypeFormat)}' is a managed type or contains one.";

        if (forNativeContainer == false)
            return null;

        if (field.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer)
            return "a NativeArray can't hold pointers. Use IntPtr, put the pointer into a struct, or turn off GenerateNativeContainer.";

        return field.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? "a NativeArray can't hold nullable values."
            : null;
    }

    /// <summary>
    /// The field's name, or the property's if the compiler made the field for one.
    /// </summary>
    private static string GetName(IFieldSymbol field) => field.AssociatedSymbol?.Name ?? field.Name;

    private static string GetPath(string prefix, string name) => prefix.Length == 0 ? name : $"{prefix}_{name}";

    private static AccessorField[] BuildAccessorNodes(
        INamedTypeSymbol structType,
        string pathPrefix,
        in GenerationParamsView parameters,
        LayoutCache layoutCache,
        int baseByteOffset = 0)
    {
        var nodes = new List<AccessorField>();

        foreach (var member in layoutCache.GetFields(structType))
        {
            var type = member.Field.Type;
            var offset = baseByteOffset + member.Offset;
            var currentPath = GetPath(pathPrefix, GetName(member.Field));

            // Split as well, or exactly one SoA array
            var isSplit = layoutCache.GetOrCreate(type).IsSplittable;
            var suffix = parameters.AllowBitPacking && type.SpecialType == SpecialType.System_Boolean ? "BitArray" : "Ptr";

            nodes.Add(new AccessorField(
                type.SpecialType,
                type.ToDisplayString(TypeFormat),
                isSplit ? string.Empty : currentPath + suffix,
                offset,
                isSplit
                    ? BuildAccessorNodes((INamedTypeSymbol)type, currentPath, in parameters, layoutCache, offset)
                    : Array.Empty<AccessorField>()
            ));
        }

        nodes.Sort((a, b) => b.RootByteOffset.CompareTo(a.RootByteOffset));

        return nodes.ToArray();
    }

    private static T? ExtractNamedArgumentOrNull<T>(in ImmutableArray<KeyValuePair<string, TypedConstant>> namedArguments, string key)
        where T : class
    {
        foreach (var pair in namedArguments)
        {
            if (pair.Key.Equals(key) == false)
                continue;

            return pair.Value.Value as T;
        }

        return null;
    }

    private static T ExtractNamedArgumentOrDefault<T>(in ImmutableArray<KeyValuePair<string, TypedConstant>> namedArguments, string key)
        where T : unmanaged
    {
        foreach (var pair in namedArguments)
        {
            if (pair.Key.Equals(key) == false)
                continue;

            // An argument that doesn't compile has no value
            return pair.Value.Value is T value ? value : default;
        }
        
        return default;
    }
    
    private static T ExtractConstructorArgumentOrDefault<T>(in ImmutableArray<TypedConstant> constants, int index, T fallback)
        where T : unmanaged
    {
        if (constants.IsDefaultOrEmpty || constants.Length <= index)
            return fallback;

        if (constants[index].Value is T result)
            return result;

        return fallback;
    }
    
    private static void GenerateContainers(SourceProductionContext context, StructMetadata metadata, HashSet<string> fileNames)
    {
        if (metadata.IsEmpty)
            return;
        
        var unsafeStructName = metadata.UnsafeName;

        FieldMetadata field;
        BitFlagMetadata flag;
        var fields = metadata.Fields;
        var flags = metadata.Flags;
        
        var fieldPtrNames = Array.Empty<string>();
        var flagBitArrayNames = Array.Empty<string>();
        var accessors = metadata.Accessors;
        
        // What the arrays before a field take per element: a number, plus the sizes only known at runtime
        var fieldOffsets = Array.Empty<string>();
        var fieldOffsetNames = Array.Empty<string>();
        var flagBitIndexNames = Array.Empty<string>();

        var elementSize = 0;
        var paddingPerElement = 0;
        var alignment = 1;
        var runtimeSizes = string.Empty;
        
        if (fields.Length > 0)
        {
            fieldPtrNames = new string[fields.Length];
            fieldOffsets = new string[fields.Length - 1];
            fieldOffsetNames = new string[fields.Length - 1];

            for (int i = 0; i < fields.Length; i++)
            {
                field = fields[i];
                fieldPtrNames[i] = $"{field.Path}Ptr";

                if (i > 0)
                {
                    fieldOffsets[i - 1] = Sum(elementSize, runtimeSizes);
                    fieldOffsetNames[i - 1] = $"{field.Path}ByteOffset";
                }

                elementSize += field.Size;
                paddingPerElement += field.Size - field.RawSize;
                alignment = Math.Max(field.Alignment, alignment);

                if (field.IsRuntimeSized)
                    runtimeSizes += $" + {field.Path}Stride";
            }
        }

        if (flags.Length > 0)
        {
            flagBitArrayNames = new string[flags.Length];
            flagBitIndexNames = new string[flags.Length - 1];
            
            flagBitArrayNames[0] = $"{flags[0].Path}BitArray";

            for (int i = 1; i < flags.Length; i++)
            {
                flag = flags[i];
                flagBitArrayNames[i] = $"{flag.Path}BitArray";
                flagBitIndexNames[i - 1] = $"{flag.Path}BitIndex";
            }
        }
        
        // The bit arrays are read in blocks of 8 bytes
        if (flags.Length > 0)
            alignment = Math.Max(alignment, 8);

        var hasRuntimeSizes = runtimeSizes.Length > 0;
        var writer = new CodeBuilder(new StringBuilder(16_384));

        #region Unsafe Generation
        
        writer.AppendLine(
                """
                //┌────────────────────────────────────────────────────────────────────────────────┐
                //│ <auto-generated>                                                               │
                //│     This code was generated by a tool.                                         │
                //│     (https://github.com/Saesentsessis/Unity-SoA-Generator)                     │
                //│                                                                                │
                //│     Changes to this file may cause incorrect behavior and will be lost if the  │
                //│     code is regenerated.                                                       │
                //│ </auto-generated>                                                              │
                //└────────────────────────────────────────────────────────────────────────────────┘
                using System;
                using System.Runtime.CompilerServices;
                using System.Diagnostics;
                using Unity.Burst;
                using Unity.Collections;
                using Saesentsessis.Collections;
                using Unity.Collections.LowLevel.Unsafe;
                using Unity.Mathematics;
                using Unity.Jobs;
                using Saesentsessis.DOD.SoA;
                """)
            .AppendLine();

        var hasNamespace = string.IsNullOrEmpty(metadata.Namespace) == false;
        
        if (hasNamespace)
            writer.Append("namespace ").AppendLine(metadata.Namespace)
                .OpenScope();
                
        writer.Append("public unsafe partial struct ").Append(unsafeStructName).AppendLine(" : IStructureOfArrays,").IncrementIndent()
            .AppendLine("IDisposable,")
            .AppendLine("INativeDisposable,")
            .Append("IEquatable<").Append(unsafeStructName).AppendLine(">").DecrementIndent()
            .OpenScope();

        #region Fields

        #region Constants

        // Bit arrays count their bits in whole blocks of 64, in an int
        const int maxFlagCapacity = int.MaxValue & ~63;

        writer.Append("public const int MaxCapacity = ").Append(flags.Length > 0 ? maxFlagCapacity : int.MaxValue).EndLine();

        if (hasRuntimeSizes == false)
            writer.Append("public const int ElementSize = ").Append(elementSize).EndLine()
                .Append("public const int PaddingPerElement = ").Append(paddingPerElement).EndLine();

        writer.Append("public const int FlagCount = ").Append(flags.Length).EndLine()
            .Append("public const int Alignment = ").Append(alignment).EndLine();

        if (hasRuntimeSizes)
        {
            var runtimePadding = string.Concat(fields.Where(f => f.IsRuntimeSized).Select(f => $" + {f.Path}Stride - {f.SizeExpression}"));

            writer.AppendLine()
                .AppendLine("// The generator can't know the size of some types. Rounded up, so that the arrays behind them stay aligned.");

            foreach (var runtimeSized in fields.Where(f => f.IsRuntimeSized))
                writer.Append("private static int ").Append(runtimeSized.Path).Append("Stride => Bitwise.AlignUp(")
                    .Append(runtimeSized.SizeExpression).AppendLine(", 8);");

            writer.Append("public static int ElementSize => ").Append(Sum(elementSize, runtimeSizes)).EndLine()
                .Append("public static int PaddingPerElement => ").Append(Sum(paddingPerElement, runtimePadding)).EndLine();
        }

        // Write offsets for fields
        for (int i = 0; i < fieldOffsets.Length; i++)
            writer.Append(hasRuntimeSizes ? "private static int " : "private const int ").Append(fieldOffsetNames[i])
                .Append(hasRuntimeSizes ? " => " : " = ").Append(fieldOffsets[i]).EndLine();
        
        // Write constant bit indices for flags
        for (int i = 0; i < flagBitIndexNames.Length; i++)
            writer.Append("private const int ").Append(flagBitIndexNames[i]).Append(" = ").Append(i + 1).EndLine();
        
        #endregion // Constants

        #region Instance
        
        writer.AppendLine();
        
        writer.AppendLine("[NativeDisableUnsafePtrRestriction]")
            .AppendLine("private void* _dataPtr;")
            .AppendLine("private int _capacity;")
            .AppendLine("private AllocatorManager.AllocatorHandle _allocator;");
        
        #endregion // Instance
        
        #endregion // Fields
        
        #region Constructors
        
        writer.AppendLine()
            // Summary
            .AppendLine("/// <summary>")
            .Append("/// Initializes and returns an instance of ").Append(unsafeStructName).AppendLine(".")
            .AppendLine("/// </summary>")
            .AppendLine("/// <param name=\"initialCapacity\">The initial capacity of the container.</param>")
            .AppendLine("/// <param name=\"allocator\">The allocator to use.</param>")
            .AppendLine("/// <param name=\"options\">Whether newly allocated bytes should be zeroed out.</param>")
            // Constructor declaration
            .Append("public ").Append(unsafeStructName).AppendLine("(int initialCapacity, AllocatorManager.AllocatorHandle allocator,").IncrementIndent()
            .AppendLine("NativeArrayOptions options = NativeArrayOptions.UninitializedMemory)").DecrementIndent()
            .OpenScope()
            // Constructor body start
            .AppendLine("CollectionUtils.CheckCapacityInRange(initialCapacity, MaxCapacity);");

        WriteSizeChecks(writer, fields);

        writer.AppendLine()
            .AppendLine("_allocator = allocator;")
            .AppendLine("_capacity = initialCapacity;")
            .AppendLine();

        if (flags.Length > 0)
            writer.AppendLine("var byteSize = Bitwise.ComputeByteSize(ElementSize, _capacity, FlagCount);")
                .AppendLine("_dataPtr = SoAUnsafeUtility.Allocate(ref _allocator, byteSize, Alignment);");
        else
            writer.AppendLine("_dataPtr = _allocator.Allocate(ElementSize, Alignment, _capacity);");
            
        writer.AppendLine()
            .AppendLine("if ((options & NativeArrayOptions.ClearMemory) == 0)").IncrementIndent()
            .AppendLine("return;").DecrementIndent()
            .AppendLine()
            .AppendLine(flags.Length > 0
                ? "UnsafeUtility.MemClear(_dataPtr, byteSize);"
                : "UnsafeUtility.MemClear(_dataPtr, (long)_capacity * ElementSize);")
            // Constructor body end
            .CloseScope();

        #endregion // Constructors

        #region Properties

        #region Shared
        
        // IStructureOfArrays.ElementSize and IStructureOfArrays.FlagCount properties
        writer.AppendLine()
            .AppendLine("int IStructureOfArrays.ElementSize => CollectionUtils.AssumePositive(ElementSize);")
            .AppendLine("int IStructureOfArrays.FlagCount => CollectionUtils.AssumePositive(FlagCount);");
        
        // DataPtr property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Dense storage for SoA fields data.")
            .AppendLine("/// </summary>")
            .AppendLine("public void* DataPtr")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("get => _dataPtr;")
            .CloseScope();
        
        // Capacity property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// The number of elements that can fit in the internal buffer.")
            .AppendLine("/// </summary>")
            .AppendLine("/// <value>The number of elements that can fit in the internal buffer.</value>")
            .AppendLine("public int Capacity")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("readonly get => CollectionUtils.AssumePositive(_capacity);")
            .AppendLine("set => SetCapacity(value);")
            .CloseScope();
        
        // Allocator property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// The allocator used to create the internal buffer.")
            .AppendLine("/// </summary>")
            .AppendLine("public AllocatorManager.AllocatorHandle Allocator")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("get => _allocator;")
            .CloseScope();
        
        // IsCreated property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Whether this list has been allocated (and not yet deallocated).")
            .AppendLine("/// </summary>")
            .AppendLine("/// <value>True if this list has been allocated (and not yet deallocated).</value>")
            .AppendLine("public readonly bool IsCreated")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("get => _dataPtr != null;")
            .CloseScope();
        
        // ByteSize property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// The size of an internal buffer in bytes (e.g. amount of allocated memory).")
            .AppendLine("/// </summary>")
            .AppendLine("public readonly long ByteSize")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("get => Bitwise.ComputeByteSize(ElementSize, _capacity, FlagCount);")
            .CloseScope();
        
        #endregion // Shared

        #region Generated

        // Fields
        if (fields.Length > 0)
        {
            field = fields[0];

            // First property
            writer.AppendLine()
                .AppendLine("/// <summary>")
                .Append("/// Raw memory accessor for ").Append(field.Path).AppendLine(" array.")
                .AppendLine("/// </summary>")
                .Append("public ").Append(field.TypeName).Append("* ").AppendLine(fieldPtrNames[0])
                .OpenScope()
                .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
                .Append("get => (").Append(field.TypeName).AppendLine("*)_dataPtr;")
                .CloseScope();

            // Other properties
            for (int i = 1; i < fields.Length; i++)
            {
                field = fields[i];
                var fieldPtrName = fieldPtrNames[i];
                var fieldOffsetName = fieldOffsetNames[i - 1];

                writer.AppendLine()
                    .AppendLine("/// <summary>")
                    .Append("/// Raw memory accessor for ").Append(field.Path).AppendLine(" array.")
                    .AppendLine("/// </summary>")
                    .Append("public ").Append(field.TypeName).Append("* ").AppendLine(fieldPtrName)
                    .OpenScope()
                    .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
                    .Append("get => (").Append(field.TypeName).Append("*)((byte*)_dataPtr + (long)_capacity * ")
                    .Append(fieldOffsetName).AppendLine(");")
                    .CloseScope();
            }
        }

        // Flags
        if (flags.Length > 0)
        {
            flag = flags[0];

            writer.AppendLine()
                .AppendLine("/// <summary>")
                .Append("/// Flag accessor for ").Append(flag.Path).AppendLine(" as bit array.")
                .AppendLine("/// </summary>")
                .Append("public UnsafeBitArray ").AppendLine(flagBitArrayNames[0])
                .OpenScope()
                .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
                .AppendLine("get")
                .OpenScope()
                .AppendLine("var byteSize = Bitwise.GetBlockCount(_capacity);")
                .AppendLine("var byteOffset = Bitwise.AlignUp((long)_capacity * ElementSize, 8);")
                .AppendLine("var result = new UnsafeBitArray((byte*)_dataPtr + byteOffset, byteSize, AllocatorManager.None);")
                .AppendLine("result.Length = _capacity;")
                .AppendLine("return result;")
                .CloseScope()
                .CloseScope();

            for (int i = 1; i < flags.Length; i++)
            {
                flag = flags[i];
                var flagBitArrayName = flagBitArrayNames[i];
                var flagBitIndexName = flagBitIndexNames[i - 1];
                
                writer.AppendLine()
                    .AppendLine("/// <summary>")
                    .Append("/// Flag accessor for ").Append(flag.Path).AppendLine(" as bit array.")
                    .AppendLine("/// </summary>")
                    .Append("public UnsafeBitArray ").AppendLine(flagBitArrayName)
                    .OpenScope()
                    .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
                    .AppendLine("get")
                    .OpenScope()
                    .AppendLine("var byteSize = Bitwise.GetBlockCount(_capacity);")
                    .Append("var byteOffset = Bitwise.AlignUp((long)_capacity * ElementSize, 8) + (long)byteSize * ").Append(flagBitIndexName).EndLine()
                    .AppendLine("var result = new UnsafeBitArray((byte*)_dataPtr + byteOffset, byteSize, AllocatorManager.None);")
                    .AppendLine("result.Length = _capacity;")
                    .AppendLine("return result;")
                    .CloseScope()
                    .CloseScope();
            }
        }

        #endregion // Generated
        
        #region Uniform Accessors
        
        foreach (var accessor in accessors)
        {
            writer.AppendLine()
                .AppendLine("/// <summary>")
                .Append("/// An accessor of a flattened property of type ").Append(accessor.TypeName).Append('.').AppendLine()
                .AppendLine("/// </summary>")
                .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
                .Append("public ").Append(accessor.TypeName).Append(" Get").Append(accessor.Name).AppendLine("(int index)")
                .OpenScope();
            
            writer.Append(accessor.TypeName).AppendLine(" result;")
                .AppendLine("byte* resultPtr = (byte*)&result;")
                .AppendLine();
            
            WriteNodes(writer, accessor.Nodes);
            
            writer.AppendLine()
                .AppendLine("return result;")
                .CloseScope();
        }

        #endregion // Uniform Accessors
        
        #endregion // Properties

        #region Methods

        // SetCapacity method
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Sets the capacity.")
            .AppendLine("/// </summary>")
            .AppendLine("/// <param name=\"capacity\">The new capacity.</param>")
            .AppendLine("public void SetCapacity(int capacity)")
            .OpenScope()
            .AppendLine("SetCapacity(ref _allocator, capacity);")
            .CloseScope();
        
        // SetCapacity method
        writer.AppendLine()
            .AppendLine("private void SetCapacity<U>(ref U allocator, int capacity)").IncrementIndent()
            .AppendLine("where U : unmanaged, AllocatorManager.IAllocator").DecrementIndent()
            .OpenScope()
            .AppendLine("CollectionUtils.CheckCapacityInRange(capacity, MaxCapacity);")
            .AppendLine()
            .AppendLine(fields.Length == 0 ? "var sizeOf = 1;" : "var sizeOf = ElementSize;")
            .AppendLine("var newCapacity = math.max(capacity, CollectionHelper.CacheLineSize / sizeOf);")
            .AppendLine("long ceilPow2 = math.ceilpow2((long)newCapacity);")
            .AppendLine("newCapacity = (int)math.min(MaxCapacity, ceilPow2);")
            .AppendLine()
            .AppendLine("if (newCapacity == _capacity)").IncrementIndent()
            .AppendLine("return;").DecrementIndent()
            .AppendLine()
            .AppendLine("ResizeExact(ref allocator, newCapacity);")
            .CloseScope();
        
        // ResizeExact method
        writer.AppendLine()
            .AppendLine("private void ResizeExact(int capacity)")
            .OpenScope()
            .AppendLine("ResizeExact(ref _allocator, capacity);")
            .CloseScope();
        
        // ResizeExact method
        writer.AppendLine()
            .AppendLine("private void ResizeExact<U>(ref U allocator, int newCapacity)")
            .AppendLine("where U : unmanaged, AllocatorManager.IAllocator")
            .OpenScope()
            .AppendLine("newCapacity = math.max(0, newCapacity);")
            .AppendLine()
            .AppendLine("CollectionUtils.CheckAllocator(Allocator);")
            .AppendLine("void* newDataPtr = null;")
            .AppendLine()
            .AppendLine("if (newCapacity > 0)")
            .OpenScope();
        
        if (flags.Length > 0)
            writer.AppendLine("var byteSize = Bitwise.ComputeByteSize(ElementSize, newCapacity, FlagCount);")
                .AppendLine("newDataPtr = SoAUnsafeUtility.Allocate(ref _allocator, byteSize, Alignment);");
        else
            writer.AppendLine("newDataPtr = _allocator.Allocate(ElementSize, Alignment, newCapacity);");

        writer.AppendLine()
            .AppendLine("if (Capacity > 0)")
            .OpenScope()
            .AppendLine("var itemsToCopy = math.min(newCapacity, _capacity);");

        // ResizeExact: Copy fields
        if (fields.Length > 0)
        {
            field = fields[0];
            writer.AppendLine()
                .Append("// Copying ").AppendLine(field.Path)
                .AppendLine("void* dstPtr = newDataPtr;")
                .AppendLine("void* srcPtr = _dataPtr;")
                .Append("UnsafeUtility.MemCpy(dstPtr, srcPtr, (long)itemsToCopy * ").Append(field.SizeExpression).AppendLine(");");

            for (int i = 1; i < fields.Length; i++)
            {
                field = fields[i];
                var fieldOffsetName = fieldOffsetNames[i - 1];

                writer.AppendLine()
                    .Append("// Copying ").AppendLine(field.Path)
                    .Append("dstPtr = (byte*)newDataPtr + (long)newCapacity * ").Append(fieldOffsetName).EndLine()
                    .Append("srcPtr = (byte*)_dataPtr + (long)_capacity * ").Append(fieldOffsetName).EndLine()
                    .Append("UnsafeUtility.MemCpy(dstPtr, srcPtr, (long)itemsToCopy * ").Append(field.SizeExpression).AppendLine(");");
            }
        }

        // ResizeExact: Copy flags
        if (flags.Length > 0)
        {
            flag = flags[0];
            writer.AppendLine()
                .Append("// Copying ").AppendLine(flag.Path)
                .Append("byte* dstBlockPtr = (byte*)newDataPtr").AppendLine(fields.Length == 0 ? ";" : " + Bitwise.AlignUp((long)newCapacity * ElementSize, 8);")
                .Append("byte* srcBlockPtr = (byte*)_dataPtr").AppendLine(fields.Length == 0 ? ";" : " + Bitwise.AlignUp((long)_capacity * ElementSize, 8);")
                .AppendLine("var copySize = Bitwise.GetBlockCount(itemsToCopy);")
                .AppendLine("UnsafeUtility.MemCpy(dstBlockPtr, srcBlockPtr, copySize);");

            if (flags.Length > 1)
                writer.AppendLine()
                    .AppendLine("var dstBlockSize = Bitwise.GetBlockCount(newCapacity);")
                    .AppendLine("var srcBlockSize = Bitwise.GetBlockCount(_capacity);");

            for (int i = 1; i < flags.Length; i++)
            {
                flag = flags[i];
                
                writer.AppendLine()
                    .Append("// Copying ").AppendLine(flag.Path)
                    .AppendLine("dstBlockPtr += dstBlockSize;")
                    .AppendLine("srcBlockPtr += srcBlockSize;")
                    .AppendLine("UnsafeUtility.MemCpy(dstBlockPtr, srcBlockPtr, copySize);");
            }
        }

        writer.CloseScope()
            .CloseScope()
            .AppendLine()
            .AppendLine("if (CollectionUtils.ShouldDeallocate(allocator.Handle))").IncrementIndent()
            .AppendLine("AllocatorManager.Free(allocator.Handle, _dataPtr);").DecrementIndent()
            .AppendLine()
            .AppendLine("_dataPtr = newDataPtr;")
            .AppendLine("_capacity = newCapacity;")
            .CloseScope();
        
        // Equality methods
        writer.AppendLine()
            .Append("public bool Equals(").Append(unsafeStructName).AppendLine(" other)")
            .OpenScope()
            .AppendLine("return _dataPtr == other._dataPtr && _capacity == other._capacity;")
            .CloseScope()
            .AppendLine()
            .AppendLine("[BurstDiscard]")
            .AppendLine("public override bool Equals(object obj)")
            .OpenScope()
            .Append("return obj is ").Append(unsafeStructName).AppendLine(" other && Equals(other);")
            .CloseScope()
            .AppendLine()
            .AppendLine("public override int GetHashCode() => (int)_dataPtr * 397 ^ _capacity;")
            .AppendLine()
            .Append("public static bool operator ==(").Append(unsafeStructName).Append(" left, ").Append(unsafeStructName).AppendLine(" right) => left.Equals(right);")
            .Append("public static bool operator !=(").Append(unsafeStructName).Append(" left, ").Append(unsafeStructName).AppendLine(" right) => !left.Equals(right);");
        
        // Dispose method
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Releases all resources (memory).")
            .AppendLine("/// </summary>")
            .AppendLine("public void Dispose()")
            .OpenScope()
            .AppendLine("if (IsCreated == false)").IncrementIndent()
            .AppendLine("return;").DecrementIndent()
            .AppendLine()
            .AppendLine("if (CollectionUtils.ShouldDeallocate(Allocator))")
            .OpenScope()
            .AppendLine("AllocatorManager.Free(Allocator, DataPtr);")
            .AppendLine("_allocator = AllocatorManager.Invalid;")
            .CloseScope()
            .AppendLine()
            .AppendLine("_dataPtr = null;")
            .AppendLine("_capacity = 0;")
            .CloseScope();
        
        // Dispose method (Native)
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Creates and schedules a job that frees the memory of this data structure.")
            .AppendLine("/// </summary>")
            .AppendLine("/// <param name=\"inputDeps\">The dependency for the new job.</param>")
            .AppendLine("/// <returns>The handle of the new job. The job depends upon `inputDeps` and frees the memory of this data structure.</returns>")
            .AppendLine("public JobHandle Dispose(JobHandle inputDeps)")
            .OpenScope()
            .AppendLine("if (IsCreated == false)").IncrementIndent()
            .AppendLine("return inputDeps;").DecrementIndent()
            .AppendLine()
            .AppendLine("if (CollectionUtils.ShouldDeallocate(Allocator))")
            .OpenScope()
            .AppendLine("var jobHandle = new UnsafeDisposeJob")
            .OpenScope()
            .AppendLine("Ptr = _dataPtr,")
            .AppendLine("Allocator = _allocator").DecrementIndent()
            .AppendLine("}.Schedule(inputDeps);")
            .AppendLine()
            .AppendLine("_dataPtr = null;")
            .AppendLine("_capacity = 0;")
            .AppendLine("_allocator = AllocatorManager.Invalid;")
            .AppendLine()
            .AppendLine("return jobHandle;")
            .CloseScope()
            .AppendLine()
            .AppendLine("_dataPtr = null;")
            .AppendLine("_capacity = 0;")
            .AppendLine()
            .AppendLine("return inputDeps;")
            .CloseScope();
        
        // GetRequiredByteSize method
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// The number of bytes a buffer must span to back a container of the given capacity.")
            .AppendLine("/// </summary>")
            .AppendLine("/// <param name=\"capacity\">The capacity the buffer is laid out for.</param>")
            .AppendLine("/// <returns>The required size of the data block in bytes.</returns>")
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("public static long GetRequiredByteSize(int capacity)")
            .OpenScope()
            .AppendLine("return Bitwise.ComputeByteSize(ElementSize, capacity, FlagCount);")
            .CloseScope();

        // ConvertExistingDataToSoA method
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .Append("/// Reinterprets an existing buffer as a ").Append(unsafeStructName).AppendLine(" without copying.")
            .AppendLine("/// </summary>")
            .AppendLine("/// <param name=\"dataPtr\">")
            .AppendLine("/// Base address of a buffer already laid out for exactly the given capacity. It must span at")
            .AppendLine("/// least GetRequiredByteSize(capacity) bytes and be aligned to the Alignment constant.")
            .AppendLine("/// </param>")
            .AppendLine("/// <param name=\"capacity\">")
            .AppendLine("/// The capacity the buffer was laid out for. This is the stride of every field array rather")
            .AppendLine("/// than a bounds hint, so a mismatch silently misaligns every array past the first.")
            .AppendLine("/// </param>")
            .AppendLine("/// <param name=\"allocator\">")
            .AppendLine("/// Allocator.None to create a non-owning view, in which case Dispose leaves the buffer alone.")
            .AppendLine("/// Any deallocating handle transfers ownership of the buffer to the returned container.")
            .AppendLine("/// </param>")
            .Append("/// <returns>A ").Append(unsafeStructName).AppendLine(" aliasing the supplied buffer.</returns>")
            .AppendLine("/// <remarks>")
            .AppendLine("/// A container created over a non-owning allocator must be treated as fixed capacity, since")
            .AppendLine("/// SetCapacity reallocates through the allocator it was handed.")
            .AppendLine("/// </remarks>")
            .Append("public static ").Append(unsafeStructName).AppendLine(" ConvertExistingDataToSoA(void* dataPtr, int capacity,").IncrementIndent()
            .AppendLine("AllocatorManager.AllocatorHandle allocator)").DecrementIndent()
            .OpenScope()
            .AppendLine("SoAUnsafeUtility.CheckConvertArguments(dataPtr, capacity, ElementSize, FlagCount, Alignment, MaxCapacity);");

        WriteSizeChecks(writer, fields);

        writer.AppendLine()
            .Append(unsafeStructName).AppendLine(" result = default;")
            .AppendLine("result._dataPtr = dataPtr;")
            .AppendLine("result._capacity = capacity;")
            .AppendLine("result._allocator = allocator;")
            .AppendLine()
            .AppendLine("return result;")
            .CloseScope();

        // Create method
        writer.AppendLine()
            .Append("internal static ").Append(unsafeStructName).AppendLine("* Create<U>(int initialCapacity, ref U allocator, NativeArrayOptions options)").IncrementIndent()
            .AppendLine("where U : unmanaged, AllocatorManager.IAllocator").DecrementIndent()
            .OpenScope()
            .Append("var sizeOf = UnsafeUtility.SizeOf<").Append(unsafeStructName).AppendLine(">();")
            .Append("var alignOf = UnsafeUtility.AlignOf<").Append(unsafeStructName).AppendLine(">();")
            .Append("var containerPtr = (").Append(unsafeStructName).AppendLine("*)allocator.Allocate(sizeOf, alignOf);")
            .Append("*containerPtr = new ").Append(unsafeStructName).AppendLine("(initialCapacity, allocator.Handle, options);")
            .AppendLine("return containerPtr;")
            .CloseScope();
        
        #endregion
        
        // Struct and namespace end
        writer.CloseScope();
        
        if (hasNamespace)
            writer.CloseScope();
        
        context.AddSource(GetFreeFileName(fileNames, metadata.UnsafeFileName), writer.ToSourceText(Encoding.UTF8));

        #endregion // Unsafe Generation

        if (metadata.GenerateNativeContainer == false)
            return;

        #region Native Generation

        var nativeStructName = metadata.NativeName;
        
        writer.Clear();
        
        writer.AppendLine(
                """
                //┌────────────────────────────────────────────────────────────────────────────────┐
                //│ <auto-generated>                                                               │
                //│     This code was generated by a tool.                                         │
                //│     (https://github.com/Saesentsessis/Unity-SoA-Generator)                     │
                //│                                                                                │
                //│     Changes to this file may cause incorrect behavior and will be lost if the  │
                //│     code is regenerated.                                                       │
                //│ </auto-generated>                                                              │
                //└────────────────────────────────────────────────────────────────────────────────┘
                using System;
                using System.Runtime.CompilerServices;
                using System.Runtime.InteropServices;
                using System.Diagnostics;
                using Unity.Burst;
                using Unity.Collections;
                using Saesentsessis.Collections;
                using Unity.Collections.LowLevel.Unsafe;
                using Unity.Mathematics;
                using Unity.Jobs;
                using Saesentsessis.DOD.SoA;
                """)
            .AppendLine();

        if (hasNamespace)
            writer.Append("namespace ").AppendLine(metadata.Namespace)
                .OpenScope();
        
        // With a handle per array the container itself is no native container: the job system tracks one handle per
        // native container, so each handle sits in one of its own (SoASafetyHandle).
        var perArray = metadata.SafetyHandlePerArray;
        var fieldSafetyNames = Array.Empty<string>();
        var flagSafetyNames = Array.Empty<string>();
        var safetyNames = Array.Empty<string>();

        if (perArray)
        {
            fieldSafetyNames = fields.Select(f => $"{f.Path}Safety").ToArray();
            flagSafetyNames = flags.Select(f => $"{f.Path}Safety").ToArray();
            safetyNames = new[] { ContainerSafetyName }.Concat(fieldSafetyNames).Concat(flagSafetyNames).ToArray();
        }

        writer.AppendLine("[StructLayout(LayoutKind.Sequential)]");

        if (perArray)
            writer.AppendLine("// Its safety handles are native containers instead");
        else
            writer.AppendLine("[NativeContainer]");

        writer.AppendLine("[DebuggerDisplay(\"Capacity = {_containerPtr == null ? default : _containerPtr->Capacity}\")]")
            .Append("public unsafe partial struct ").Append(nativeStructName).AppendLine(" : IStructureOfArrays,").IncrementIndent()
            .AppendLine("IDisposable,")
            .AppendLine("INativeDisposable,")
            .Append("IEquatable<").Append(nativeStructName).AppendLine(">").DecrementIndent()
            .OpenScope();

        #region Fields
        
        #region Instance

        writer.AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS");

        if (perArray)
        {
            writer.AppendLine("/// <summary>")
                .AppendLine("/// A fixed array of safety handles: one for the container itself (its capacity and memory), then one per array.")
                .AppendLine("/// Fields, because C# has no fixed buffers of structs and the job system finds handles through fields.")
                .AppendLine("/// </summary>")
                .AppendLine("[StructLayout(LayoutKind.Sequential)]")
                .AppendLine("private struct SafetyHandles")
                .OpenScope();

            foreach (var safetyName in safetyNames)
                writer.Append("public SoASafetyHandle ").Append(safetyName).AppendLine(";");

            writer.CloseScope()
                .AppendLine()
                .Append("private const int SafetyHandleCount = ").Append(safetyNames.Length.ToString()).AppendLine(";")
                .AppendLine("private SafetyHandles _safety;");
        }
        else
            writer.AppendLine("// State field to track the safety handle lifecycle. Should be called")
                .AppendLine("// exactly \"m_Safety\", as Unity searches this field by name.")
                .AppendLine("internal AtomicSafetyHandle m_Safety;")
                .Append("internal static readonly SharedStatic<int> s_staticSafetyId = SharedStatic<int>.GetOrCreate<").Append(nativeStructName).AppendLine(">();");

        writer.AppendLineRaw("#endif")
            .AppendLine()
            .AppendLine("[NativeDisableUnsafePtrRestriction]")
            .Append("private ").Append(unsafeStructName).AppendLine("* _containerPtr;");
        
        #endregion // Instance
        
        #endregion // Fields

        var structureReadCheck = perArray
            ? $"_safety.{ContainerSafetyName}.CheckRead();"
            : "AtomicSafetyHandle.CheckReadAndThrow(m_Safety);";

        #region Constructors

        writer.AppendLine()
            .AppendLine("/// <summary>")
            .Append("/// Initializes and returns an instance of ").Append(nativeStructName).AppendLine(".")
            .AppendLine("/// </summary>")
            .AppendLine("/// <param name=\"initialCapacity\">The initial capacity of the container.</param>")
            .AppendLine("/// <param name=\"allocator\">The allocator to use.</param>")
            .AppendLine("/// <param name=\"options\">Whether newly allocated bytes should be zeroed out.</param>")
            .Append("public ").Append(nativeStructName).AppendLine("(int initialCapacity, AllocatorManager.AllocatorHandle allocator,").IncrementIndent()
            .AppendLine("NativeArrayOptions options = NativeArrayOptions.UninitializedMemory)").DecrementIndent()
            .OpenScope()
            .AppendLine("CollectionUtils.CheckAllocator(allocator.Handle);")
            .Append("_containerPtr = ").Append(unsafeStructName).AppendLine(".Create(initialCapacity, ref allocator, options);")
            .AppendLine()
            .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS");

        if (perArray)
            writer.AppendLine("_safety = default;")
                .AppendLine("fixed (SafetyHandles* handles = &_safety)").IncrementIndent()
                .AppendLine("SoASafetyHandle.Create((SoASafetyHandle*)handles, SafetyHandleCount, allocator);").DecrementIndent();
        else
            writer.AppendLine("m_Safety = CollectionHelper.CreateSafetyHandle(allocator);")
                .Append("CollectionHelper.SetStaticSafetyId<").Append(nativeStructName).AppendLine(">(ref m_Safety, ref s_staticSafetyId.Data);")
                .AppendLine("// A job that writes to the container may resize it, so arrays fetched before it end as well")
                .AppendLine("AtomicSafetyHandle.SetBumpSecondaryVersionOnScheduleWrite(m_Safety, true);");

        writer.AppendLineRaw("#endif")
            .CloseScope();

        #endregion // Constructors

        #region Properties

        #region Shared
        
        // IStructureOfArrays.ElementSize and IStructureOfArrays.FlagCount properties
        writer.AppendLine()
            .Append("int IStructureOfArrays.ElementSize => CollectionUtils.AssumePositive(").Append(unsafeStructName).AppendLine(".ElementSize);")
            .Append("int IStructureOfArrays.FlagCount => CollectionUtils.AssumePositive(").Append(unsafeStructName).AppendLine(".FlagCount);");
        
        // Data property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Dense storage for SoA fields data.")
            .AppendLine("/// </summary>")
            .AppendLine("public void* DataPtr")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("get => _containerPtr->DataPtr;")
            .CloseScope();
        
        // Capacity property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// The number of elements that can fit in the internal buffer.")
            .AppendLine("/// </summary>")
            .AppendLine("/// <value>The number of elements that can fit in the internal buffer.</value>")
            .AppendLine("public int Capacity")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("readonly get")
            .OpenScope()
            .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
            .AppendLine(structureReadCheck)
            .AppendLineRaw("#endif")
            .AppendLine("return CollectionUtils.AssumePositive(_containerPtr->Capacity);")
            .CloseScope()
            .AppendLine("set")
            .OpenScope()
            .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS");

        if (perArray)
        {
            writer.AppendLine("fixed (SafetyHandles* handles = &_safety)").IncrementIndent()
                .AppendLine("SoASafetyHandle.CheckWriteAndInvalidateViews((SoASafetyHandle*)handles, SafetyHandleCount);").DecrementIndent();
        }
        else
            writer.AppendLine("AtomicSafetyHandle.CheckWriteAndBumpSecondaryVersion(m_Safety);");

        writer.AppendLineRaw("#endif")
            .AppendLine("_containerPtr->SetCapacity(value);")
            .CloseScope()
            .CloseScope();
        
        // Allocator property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// The allocator used to create the internal buffer.")
            .AppendLine("/// </summary>")
            .AppendLine("public AllocatorManager.AllocatorHandle Allocator")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("get => IsCreated ? _containerPtr->Allocator : AllocatorManager.Invalid;")
            .CloseScope();
        
        // IsCreated property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Whether this list has been allocated (and not yet deallocated).")
            .AppendLine("/// </summary>")
            .AppendLine("/// <value>True if this list has been allocated (and not yet deallocated).</value>")
            .AppendLine("public readonly bool IsCreated")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("get => _containerPtr != null;")
            .CloseScope();
        
        // ByteSize property
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// The size of an internal buffer in bytes (e.g. amount of allocated memory).")
            .AppendLine("/// </summary>")
            .AppendLine("public readonly long ByteSize")
            .OpenScope()
            .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
            .AppendLine("get")
            .OpenScope()
            .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
            .AppendLine(structureReadCheck)
            .AppendLineRaw("#endif")
            .AppendLine("return CollectionUtils.AssumePositive(_containerPtr->ByteSize);")
            .CloseScope()
            .CloseScope();

        #endregion // Shared

        #region Generated

        // Fields
        for (int i = 0; i < fields.Length; i++)
        {
            field = fields[i];
            var fieldPtrName = fieldPtrNames[i];

            writer.AppendLine()
                .AppendLine("/// <summary>")
                .Append("/// NativeArray accessor for ").Append(field.Path).AppendLine(".")
                .AppendLine("/// </summary>")
                .Append("public unsafe NativeArray<").Append(field.TypeName).Append("> ").AppendLine(EscapeKeyword(field.Path))
                .OpenScope()
                .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
                .AppendLine("get")
                .OpenScope()
                .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
                .AppendLine(structureReadCheck)
                .AppendLineRaw("#endif")
                .Append("var fieldPtr = _containerPtr->").Append(fieldPtrName).AppendLine(";")
                .AppendLine("var capacity = _containerPtr->Capacity;")
                .Append("var result = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<").Append(field.TypeName).AppendLine(">").IncrementIndent()
                .AppendLine("(fieldPtr, capacity, Unity.Collections.Allocator.None);").DecrementIndent()
                .AppendLine()
                .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
                .Append("NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref result, ").Append(GetViewHandle(perArray, fieldSafetyNames, i)).AppendLine(");")
                .AppendLineRaw("#endif")
                .AppendLine("return result;")
                .CloseScope()
                .CloseScope();
        }

        // Flags
        for (int i = 0; i < flags.Length; i++)
        {
            flag = flags[i];
            var flagBitArrayName = flagBitArrayNames[i];
            
            writer.AppendLine()
                .AppendLine("/// <summary>")
                .Append("/// Flag accessor for ").Append(flag.Path).AppendLine(" as bit array.")
                .AppendLine("/// </summary>")
                .Append("public unsafe SoABitArray ").AppendLine(flagBitArrayName)
                .OpenScope()
                .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
                .AppendLine("get")
                .OpenScope()
                .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
                .AppendLine(structureReadCheck)
                .AppendLineRaw("#endif")
                .Append("var result = new SoABitArray(_containerPtr->").Append(flagBitArrayName).AppendLine(");")
                .AppendLine()
                .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
                .Append("SoAUnsafeUtility.SetAtomicSafetyHandle(ref result, ").Append(GetViewHandle(perArray, flagSafetyNames, i)).AppendLine(");")
                .AppendLineRaw("#endif")
                .AppendLine("return result;")
                .CloseScope()
                .CloseScope();
        }

        #endregion // Generated
        
        #region Uniform Accessors
        
        foreach (var accessor in accessors)
        {
            writer.AppendLine()
                .AppendLine("/// <summary>")
                .Append("/// An accessor of a flattened property of type ").Append(accessor.TypeName).AppendLine(".")
                .AppendLine("/// </summary>")
                .AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]")
                .Append("public ").Append(accessor.TypeName).Append(" Get").Append(accessor.Name).AppendLine("(int index)")
                .OpenScope()
                .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS");

            if (perArray)
            {
                writer.AppendLine(structureReadCheck);
                WriteReadChecks(writer, accessor.Nodes);
            }
            else
                writer.AppendLine("AtomicSafetyHandle.CheckReadAndThrow(m_Safety);");

            writer.AppendLineRaw("#endif")
                .AppendLine("CollectionUtils.CheckIndexInRange(index, _containerPtr->Capacity);")
                .Append("return _containerPtr->Get").Append(accessor.Name).AppendLine("(index);")
                .CloseScope();
        }

        #endregion // Uniform Accessors

        #endregion // Properties

        #region Methods

        // SetCapacity method
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Sets the capacity.")
            .AppendLine("/// </summary>")
            .AppendLine("/// <param name=\"capacity\">The new capacity.</param>")
            .AppendLine("public void SetCapacity(int capacity)").IncrementIndent()
            .AppendLine("=> Capacity = capacity;").DecrementIndent();
        
        // Equality methods
        writer.AppendLine()
            .Append("public bool Equals(").Append(nativeStructName).AppendLine(" other)")
            .OpenScope()
            .AppendLine("return _containerPtr == other._containerPtr;")
            .CloseScope()
            .AppendLine()
            .AppendLine("[BurstDiscard]")
            .AppendLine("public override bool Equals(object obj)")
            .OpenScope()
            .Append("return obj is ").Append(nativeStructName).AppendLine(" other && Equals(other);")
            .CloseScope()
            .AppendLine()
            .AppendLine("public override int GetHashCode() => (int)_containerPtr * 397 ^ Capacity;")
            .AppendLine()
            .Append("public static bool operator ==(").Append(nativeStructName).Append(" left, ").Append(nativeStructName).AppendLine(" right) => left.Equals(right);")
            .Append("public static bool operator !=(").Append(nativeStructName).Append(" left, ").Append(nativeStructName).AppendLine(" right) => !left.Equals(right);");

        WriteNativeDispose(writer, nativeStructName, perArray);

        #endregion // Methods
        
        writer.CloseScope();

        if (hasNamespace)
            writer.CloseScope();
        
        context.AddSource(GetFreeFileName(fileNames, metadata.NativeFileName), writer.ToSourceText(Encoding.UTF8));

        #endregion // Native Generation
    }
    
    /// <summary>
    /// Both Dispose methods of a native container.
    /// </summary>
    private static void WriteNativeDispose(CodeBuilder writer, string nativeStructName, bool perArray)
    {
        // Dispose method
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Releases all resources (memory and safety handles).")
            .AppendLine("/// </summary>")
            .AppendLine("public void Dispose()")
            .OpenScope();

        if (perArray)
            writer.AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
                .AppendLine("fixed (SafetyHandles* handles = &_safety)").IncrementIndent()
                .AppendLine("SoASafetyHandle.CheckExists((SoASafetyHandle*)handles, SafetyHandleCount);").DecrementIndent()
                .AppendLineRaw("#endif");
        else
            WriteExistsCheck(writer);

        writer.AppendLine("if (IsCreated == false)").IncrementIndent()
            .AppendLine("return;").DecrementIndent()
            .AppendLine()
            .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS");

        if (perArray)
            writer.AppendLine("fixed (SafetyHandles* handles = &_safety)").IncrementIndent()
                .AppendLine("SoASafetyHandle.CheckDeallocateAndRelease((SoASafetyHandle*)handles, SafetyHandleCount);").DecrementIndent();
        else
            writer.AppendLine("CollectionHelper.DisposeSafetyHandle(ref m_Safety);");

        writer.AppendLineRaw("#endif // ENABLE_UNITY_COLLECTIONS_CHECKS")
            .AppendLine("FreeMemory();")
            .AppendLine("_containerPtr = null;")
            .CloseScope();

        // Dispose method (Native)
        writer.AppendLine()
            .AppendLine("/// <summary>")
            .AppendLine("/// Creates and schedules a job that releases all resources (memory and safety handles) of this collection.")
            .AppendLine("/// </summary>")
            .AppendLine("/// <param name=\"inputDeps\">The dependency for the new job.</param>")
            .AppendLine("/// <returns>The handle of the new job. The job depends upon `inputDeps` and releases all resources (memory and safety handles) of this collection.</returns>")
            .AppendLine("public JobHandle Dispose(JobHandle inputDeps)")
            .OpenScope();

        if (perArray)
            writer.AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
                .AppendLine("fixed (SafetyHandles* handles = &_safety)").IncrementIndent()
                .AppendLine("SoASafetyHandle.CheckExists((SoASafetyHandle*)handles, SafetyHandleCount);").DecrementIndent()
                .AppendLineRaw("#endif");
        else
            WriteExistsCheck(writer);

        writer.AppendLine("if (IsCreated == false)").IncrementIndent()
            .AppendLine("return inputDeps;").DecrementIndent()
            .AppendLine()
            .AppendLine("// The job holds the safety handles, so scheduling it throws if inputDeps misses a job that uses the container.")
            .AppendLine("var handle = new DisposeJob { Container = this }.Schedule(inputDeps);")
            .AppendLine()
            .AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS");

        if (perArray)
            writer.AppendLine("fixed (SafetyHandles* handles = &_safety)").IncrementIndent()
                .AppendLine("SoASafetyHandle.Release((SoASafetyHandle*)handles, SafetyHandleCount);").DecrementIndent();
        else
            writer.AppendLine("AtomicSafetyHandle.Release(m_Safety);");

        writer.AppendLineRaw("#endif")
            .AppendLine("_containerPtr = null;")
            .AppendLine()
            .AppendLine("return handle;")
            .CloseScope();

        writer.AppendLine()
            .AppendLine("private void FreeMemory()")
            .OpenScope()
            .AppendLine("var allocator = _containerPtr->Allocator;")
            .AppendLine("_containerPtr->Dispose();")
            .AppendLine()
            .AppendLine("if (CollectionUtils.ShouldDeallocate(allocator))").IncrementIndent()
            .AppendLine("AllocatorManager.Free(allocator, _containerPtr);").DecrementIndent()
            .CloseScope()
            .AppendLine()
            .AppendLine("[BurstCompile]")
            .AppendLine("private struct DisposeJob : IJob")
            .OpenScope()
            .Append("public ").Append(nativeStructName).AppendLine(" Container;")
            .AppendLine()
            .AppendLine("public void Execute() => Container.FreeMemory();")
            .CloseScope();
    }

    /// <summary>
    /// Compares the sizes the generator calculated with the real ones. A wrong one would let arrays overlap.
    /// </summary>
    private static void WriteSizeChecks(CodeBuilder writer, ImmutableArray<FieldMetadata> fields)
    {
        foreach (var field in fields.Where(f => f.NeedsSizeCheck).GroupBy(f => f.TypeName).Select(group => group.First()))
            writer.Append("SoAUnsafeUtility.CheckSize<").Append(field.TypeName).Append(">(").Append(field.Size).AppendLine(");");
    }

    /// <summary>
    /// The safety handle for an array the container hands out: it ends when the container's memory moves.
    /// </summary>
    private static string GetViewHandle(bool perArray, string[] safetyNames, int index)
    {
        return perArray ? $"_safety.{safetyNames[index]}.AsView()" : "SoASafetyHandle.AsView(m_Safety)";
    }

    /// <summary>
    /// A sum in generated code, of a number and terms that each start with " + ".
    /// </summary>
    private static string Sum(int number, string terms) => number == 0 && terms.Length > 0 ? terms.Substring(3) : number + terms;

    private static string EscapeKeyword(string name) => SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;

    private static void WriteExistsCheck(CodeBuilder writer)
    {
        writer.AppendLineRaw("#if ENABLE_UNITY_COLLECTIONS_CHECKS")
            .AppendLine("if (AtomicSafetyHandle.IsDefaultValue(m_Safety) == false)").IncrementIndent()
            .AppendLine("AtomicSafetyHandle.CheckExistsAndThrow(m_Safety);").DecrementIndent()
            .AppendLineRaw("#endif");
    }

    /// <summary>
    /// Read checks for the arrays an accessor reads: every leaf of its nodes.
    /// </summary>
    private static void WriteReadChecks(CodeBuilder writer, IReadOnlyList<AccessorField> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.HasChildren)
            {
                WriteReadChecks(writer, node.Children);
                continue;
            }

            var suffix = node.IsFlag && node.LeafPointerName.EndsWith("BitArray") ? "BitArray" : "Ptr";
            var path = node.LeafPointerName.Substring(0, node.LeafPointerName.Length - suffix.Length);

            writer.Append("_safety.").Append(path).AppendLine("Safety.CheckRead();");
        }
    }

    private static void WriteNodes(CodeBuilder writer, IReadOnlyList<AccessorField> nodes)
    {
        if (nodes.Count == 0)
            return;

        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            var node = nodes[i];

            if (node.HasChildren)
            {
                WriteNodes(writer, node.Children);
                continue;
            }
            
            if (node.RootByteOffset == 0)
            {
                writer.Append("*(").Append(node.TypeName).Append("*)resultPtr = ")
                    .Append(node.LeafPointerName).AppendLine(node.IsFlag ? ".IsSet(index);" : "[index];");

                continue;
            }
            
            writer.Append("*(").Append(node.TypeName).Append("*)(resultPtr + ").Append(node.RootByteOffset).Append(") = ")
                .Append(node.LeafPointerName).AppendLine(node.IsFlag ? ".IsSet(index);" : "[index];");
        }
    }
    
    [Flags]
    private enum GenerationParams
    {
        AllowFlattening = 1 << 0,
        AllowBitPacking = 1 << 1,
    }

    private readonly struct GenerationParamsView
    {
        private readonly GenerationParams _value;

        public GenerationParamsView(GenerationParams value)
        {
            _value = value;
        }

        public bool AllowFlattening => (_value & GenerationParams.AllowFlattening) != 0;
        public bool AllowBitPacking => (_value & GenerationParams.AllowBitPacking) != 0;
    }
}