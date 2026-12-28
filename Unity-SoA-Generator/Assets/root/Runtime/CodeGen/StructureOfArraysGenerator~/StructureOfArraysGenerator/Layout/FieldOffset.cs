using Microsoft.CodeAnalysis;

namespace StructureOfArraysGenerator.Layout;

public readonly struct FieldOffset
{
    public IFieldSymbol Field { get; }
    public int Offset { get; }

    public FieldOffset(IFieldSymbol field, int offset)
    {
        Field = field;
        Offset = offset;
    }
}
