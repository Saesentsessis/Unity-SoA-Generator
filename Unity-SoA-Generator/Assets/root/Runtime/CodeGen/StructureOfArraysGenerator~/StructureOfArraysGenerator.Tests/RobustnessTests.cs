using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace StructureOfArraysGenerator.Tests;

/// <summary>
/// One struct the generator can't handle must not cost the others their containers: an exception or a repeated file name
/// removes all generated code of the assembly.
/// </summary>
public class RobustnessTests
{
	private const string Attributes =
		"""
		using System;
		using Saesentsessis.DOD.SoA;

		namespace Saesentsessis.DOD.SoA
		{
		    public class GenerateSoAAttribute : Attribute
		    {
		        public GenerateSoAAttribute(bool allowFieldHierarchyFlattening = true, bool allowBooleanBitPacking = true) { }
		        public string StructName { get; set; }
		        public bool GenerateNativeContainer { get; set; }
		    }

		    public class GenerateSoAUniformAccessorAttribute : Attribute { }
		}

		namespace Other { [GenerateSoA] public struct Healthy { public float X; } }

		""";

	[Theory]
	[InlineData("only bools", "[GenerateSoA] public struct A { public bool X; public bool Y; }", "UnsafeASoA")]
	[InlineData("same name in two namespaces",
		"namespace N { [GenerateSoA] public struct A { public int X; } } namespace M { [GenerateSoA] public struct A { public int X; } }",
		"UnsafeASoA", "UnsafeASoA")]
	[InlineData("attributes on two parts",
		"[GenerateSoA] public partial struct A { public int X; } [Serializable] public partial struct A { public float Y; }", "UnsafeASoA")]
	[InlineData("argument that doesn't compile yet", "[GenerateSoA(GenerateNativeContainer = foo)] public struct A { public int X; }")]
	[InlineData("accessor for a struct with an enum",
		"public enum E { V } public struct I { public byte B; public E K; public int V; } "
		+ "[GenerateSoA] public struct A { [GenerateSoAUniformAccessor] public I In; public float X; }", "UnsafeASoA")]
	public void Input_DoesNotStopTheOthers(string input, string source, params string[] containers)
	{
		GeneratorRunResult result = Run(Attributes + source);

		Assert.True(result.Exception == null, $"{input}: {result.Exception?.GetType().Name} {result.Exception?.Message}");

		List<string> generated = result.GeneratedSources.SelectMany(file => file.SourceText.ToString().Split('\n'))
			.Where(line => line.Contains(" struct ")).ToList();

		Assert.Contains(generated, line => line.Contains("UnsafeHealthySoA"));

		foreach (IGrouping<string, string> container in containers.GroupBy(name => name))
			Assert.Equal(container.Count(), generated.Count(line => line.Contains(container.Key)));
	}

	[Theory]
	[InlineData("SOA001", "[GenerateSoA] public struct A { public string Name; public int X; }", 1)]
	[InlineData("SOA001", "[GenerateSoA] public unsafe struct A { public fixed float Weights[4]; }", 1)]
	[InlineData("SOA001", "[GenerateSoA(GenerateNativeContainer = true)] public unsafe struct A { public int* Pointer; }", 1)]
	[InlineData("SOA002", "[GenerateSoA] public struct A<T> where T : unmanaged { public T X; }", 1)]
	[InlineData("SOA003", "class P { [GenerateSoA] public struct A { public int X; } } class Q { [GenerateSoA] public struct A { public int X; } }", 2)]
	[InlineData("SOA003",
		"[GenerateSoA(StructName = \"S\")] public struct A { public int X; } [GenerateSoA(StructName = \"S\")] public struct B { public int X; }", 2)]
	[InlineData("SOA004", "[GenerateSoA] public struct A { public int X; } public struct UnsafeASoA { }", 1)]
	[InlineData("SOA005", "[GenerateSoA] public struct A { public int Data; }", 1)]
	[InlineData("SOA006", "[GenerateSoA(StructName = \"My-Name\")] public struct A { public int X; }", 1)]
	public void UnsupportedStruct_IsACompileError(string id, string source, int count)
	{
		GeneratorRunResult result = Run(Attributes + source);

		Assert.Null(result.Exception);
		Assert.Equal(Enumerable.Repeat(id, count), result.Diagnostics.Select(diagnostic => diagnostic.Id));
		Assert.All(result.Diagnostics, diagnostic => Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
		Assert.All(result.Diagnostics, diagnostic => Assert.True(diagnostic.Location.IsInSource));
		Assert.Equal("Other.UnsafeHealthySoA.g.cs", Assert.Single(result.GeneratedSources).HintName);
	}

	[Theory]
	[InlineData("extended container", "[GenerateSoA] public struct A { public int X; } public partial struct UnsafeASoA { public int Count; }")]
	[InlineData("names that differ in case", "[GenerateSoA] public struct A { public int X; } [GenerateSoA] public struct a { public int X; }")]
	[InlineData("keyword as a name", "[GenerateSoA(GenerateNativeContainer = true)] public struct A { public int @class; }")]
	[InlineData("auto-property", "[GenerateSoA] public struct A { public int X { get; set; } }")]
	public void UnusualStruct_HasNoErrors(string input, string source)
	{
		GeneratorRunResult result = Run(Attributes + source);

		Assert.True(result.Exception == null, $"{input}: {result.Exception?.Message}");
		Assert.Empty(result.Diagnostics);
		Assert.All(result.GeneratedSources, file => Assert.Empty(file.SyntaxTree.GetDiagnostics()));
		Assert.Contains(result.GeneratedSources, file => file.HintName.Contains("UnsafeASoA"));
	}

	private static GeneratorRunResult Run(string source)
	{
		var options = new CSharpParseOptions(LanguageVersion.CSharp9);
		ImmutableArray<MetadataReference> references = ImmutableArray.Create<MetadataReference>(
			MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
		CSharpCompilation compilation = CSharpCompilation.Create("Test", new[] { CSharpSyntaxTree.ParseText(source, options) },
			references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

		return CSharpGeneratorDriver.Create(new[] { new SoAGenerator().AsSourceGenerator() }, parseOptions: options)
			.RunGenerators(compilation).GetRunResult().Results.Single();
	}
}
