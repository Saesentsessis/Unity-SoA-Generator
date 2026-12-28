namespace StructureOfArraysGenerator.Core;

public readonly struct FieldMetadata
{
    public string Path { get; }
    public string TypeName { get; }

    /// <summary>
    /// Bytes per element, 0 if only known at runtime (see <see cref="IsRuntimeSized"/>).
    /// </summary>
    public int Size { get; }

    public int RawSize { get; }
    public int Alignment { get; }

    /// <summary>
    /// The generated code asks for the size with sizeof.
    /// </summary>
    public bool IsRuntimeSized { get; }

    /// <summary>
    /// A struct whose calculated size the container compares with the real one if collections checks are on.
    /// </summary>
    public bool NeedsSizeCheck { get; }

    public FieldMetadata(string path, string typeName, int size, int rawSize, int alignment, bool isRuntimeSized, bool needsSizeCheck)
    {
        Path = path;
        TypeName = typeName;
        Size = isRuntimeSized ? 0 : size;
        RawSize = isRuntimeSized ? 0 : rawSize;
        Alignment = alignment;
        IsRuntimeSized = isRuntimeSized;
        NeedsSizeCheck = needsSizeCheck;
    }

    /// <summary>
    /// The size in generated code: a number or sizeof.
    /// </summary>
    public string SizeExpression => IsRuntimeSized ? $"sizeof({TypeName})" : Size.ToString();
}
