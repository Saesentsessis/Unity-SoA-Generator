using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;

namespace StructureOfArraysGenerator.Layout;

public class LayoutCache(Compilation compilation) : IDisposable
{
    private readonly Dictionary<ITypeSymbol, LayoutInfo> _layouts = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ITypeSymbol, FieldOffset[]> _fields = new(SymbolEqualityComparer.Default);

    public LayoutInfo GetOrCreate(ITypeSymbol type)
    {
        if (_layouts.TryGetValue(type, out var info))
            return info;

        // Only a struct that contains itself, which doesn't compile, ever sees this value
        _layouts[type] = LayoutInfo.KnownAtRuntime;
        return _layouts[type] = CalculateLayout(type);
    }

    /// <summary>
    /// The instance fields of a struct whose layout is exact, with their offsets in bytes.
    /// </summary>
    public IReadOnlyList<FieldOffset> GetFields(INamedTypeSymbol type)
    {
        GetOrCreate(type);
        return _fields.TryGetValue(type, out var fields) ? fields : Array.Empty<FieldOffset>();
    }

    private LayoutInfo CalculateLayout(ITypeSymbol type)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
            case SpecialType.System_Byte:
            case SpecialType.System_SByte: return LayoutInfo.Primitive(1);
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Char: return LayoutInfo.Primitive(2);
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Single: return LayoutInfo.Primitive(4);
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Double: return LayoutInfo.Primitive(8);
        }

        if (type is INamedTypeSymbol { EnumUnderlyingType: { } underlyingType })
            return GetOrCreate(underlyingType);

        // The assemblies Unity compiles against hide the fields of system types, and pointers depend on the platform
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Struct } structType || IsSystemType(structType))
            return LayoutInfo.KnownAtRuntime;

        return CalculateStructLayout(structType);
    }

    private LayoutInfo CalculateStructLayout(INamedTypeSymbol type)
    {
        var declared = DeclaredLayout.Of(type, compilation);
        var fields = new List<FieldOffset>();

        var isExact = declared.IsKnown && declared.Kind != LayoutKind.Auto;
        var canSplit = true;
        var end = 0;
        var alignment = 1;

        // The layout without attributes decides whether a struct is worth splitting
        var naturalEnd = 0;
        var naturalAlignment = 1;
        var rawSize = 0;

        foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
        {
            if (field.IsStatic || field.IsConst)
                continue;

            var layout = GetFieldLayout(field);
            isExact &= layout.IsExact;
            canSplit &= field.IsFixedSizeBuffer == false;

            naturalEnd = AlignUp(naturalEnd, layout.Alignment) + layout.AlignedSize;
            naturalAlignment = Math.Max(naturalAlignment, layout.Alignment);
            rawSize += layout.AlignedSize;

            var fieldAlignment = declared.Pack > 0 ? Math.Min(layout.Alignment, declared.Pack) : layout.Alignment;
            var offset = AlignUp(end, fieldAlignment);

            if (declared.Kind == LayoutKind.Explicit)
            {
                offset = declared.GetExplicitOffset(field);
                isExact &= offset >= 0;
                canSplit &= Overlaps(fields, offset, layout.AlignedSize) == false;
            }

            fields.Add(new FieldOffset(field, offset));
            end = Math.Max(end, offset + layout.AlignedSize);
            alignment = Math.Max(alignment, fieldAlignment);
        }

        // An empty struct still takes a byte
        var size = Math.Max(1, AlignUp(end, alignment));

        // Runtimes differ in what they make of a declared size that doesn't fit the fields
        if (declared.Size > 0)
            isExact &= declared.Size >= size && declared.Size % alignment == 0;

        if (isExact == false)
            return LayoutInfo.KnownAtRuntime;

        size = Math.Max(size, declared.Size);
        _fields[type] = fields.ToArray();

        return new LayoutInfo(size, alignment, Math.Min(rawSize, size),
            canSplit && fields.Count > 0 && AlignUp(naturalEnd, naturalAlignment) > rawSize);
    }

    private LayoutInfo GetFieldLayout(IFieldSymbol field)
    {
        if (field.IsFixedSizeBuffer == false)
            return GetOrCreate(field.Type);

        var element = GetOrCreate(((IPointerTypeSymbol)field.Type).PointedAtType);
        var size = element.AlignedSize * field.FixedSize;

        return new LayoutInfo(size, element.Alignment, size);
    }

    private bool Overlaps(List<FieldOffset> fields, int offset, int size)
    {
        foreach (var other in fields)
            if (offset < other.Offset + GetFieldLayout(other.Field).AlignedSize && other.Offset < offset + size)
                return true;

        return false;
    }

    private static bool IsSystemType(ITypeSymbol type)
    {
        return type.ContainingAssembly?.Name is not { } name || name is "mscorlib" or "netstandard" or "System" || name.StartsWith("System.");
    }

    private static int AlignUp(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    public void Dispose()
    {
        _layouts.Clear();
        _fields.Clear();
    }
}
