using Saesentsessis.DOD.SoA.CodeGen;

namespace Saesentsessis.DOD.SoA.Editor.Tests
{
	[GenerateSoA(GenerateNativeContainer = true, SafetyHandlePerArray = true)]
	public struct PreviewNativeStruct
	{
		public double Mass;
		public float Speed;
		public bool IsActive;
		public bool IsVisible;
	}

	/// <summary>A size only known at runtime: the container has properties instead of constants.</summary>
	[GenerateSoA]
	public struct PreviewRuntimeSizedStruct
	{
		public System.Guid Id;
		public int X;
	}

	[GenerateSoA(allowFieldHierarchyFlattening: false, allowBooleanBitPacking: false, StructName = "RenamedPreviewSoA",
		StructNamespace = "Saesentsessis.DOD.SoA.Editor.Tests.Renamed")]
	public struct PreviewRenamedStruct
	{
		public int Id;
		public bool Flag;
	}
}
