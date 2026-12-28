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

	[GenerateSoA(allowFieldHierarchyFlattening: false, allowBooleanBitPacking: false, StructName = "RenamedPreviewSoA",
		StructNamespace = "Saesentsessis.DOD.SoA.Editor.Tests.Renamed")]
	public struct PreviewRenamedStruct
	{
		public int Id;
		public bool Flag;
	}
}
