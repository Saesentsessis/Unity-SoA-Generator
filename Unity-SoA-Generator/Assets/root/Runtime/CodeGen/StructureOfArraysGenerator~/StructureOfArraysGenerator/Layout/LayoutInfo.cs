namespace StructureOfArraysGenerator.Layout;

public readonly struct LayoutInfo
{
    public int AlignedSize { get; }
    public int Alignment { get; }
    public int RawSize { get; }

    /// <summary>
    /// False if the generator can't know the size: pointers, and system types whose fields are hidden from it. The
    /// generated code then uses sizeof.
    /// </summary>
    public bool IsExact { get; }

    /// <summary>
    /// Whether an array of this struct would contain padding that arrays of its fields don't have.
    /// </summary>
    public bool IsSplittable { get; }

    public LayoutInfo(int alignedSize, int alignment, int rawSize, bool isSplittable = false)
    {
        AlignedSize = alignedSize;
        Alignment = alignment;
        RawSize = rawSize;
        IsSplittable = isSplittable;
        IsExact = true;
    }

    private LayoutInfo(int nominalSize)
    {
        AlignedSize = nominalSize;
        Alignment = nominalSize;
        RawSize = nominalSize;
        IsSplittable = false;
        IsExact = false;
    }

    public static LayoutInfo Primitive(int size) => new LayoutInfo(size, size, size);

    /// <summary>
    /// The generated code rounds such sizes up to 8 bytes, so that the arrays behind them stay aligned.
    /// </summary>
    public static LayoutInfo KnownAtRuntime => new LayoutInfo(8);
}
