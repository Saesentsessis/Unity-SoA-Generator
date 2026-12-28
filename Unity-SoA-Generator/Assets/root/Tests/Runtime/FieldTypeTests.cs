using System;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Saesentsessis.DOD.SoA.CodeGen;
using Unity.Burst.Intrinsics;
using Unity.Collections;

namespace Saesentsessis.DOD.SoA.Tests
{
	public enum SmallKind : byte { A, B }

	public enum Kind { A, B }

	public struct InnerWithEnum
	{
		public Kind Kind;
		public float X;
	}

	[StructLayout(LayoutKind.Sequential, Size = 32)]
	public struct InnerWithSize
	{
		public int X;
	}

	[GenerateSoA]
	public struct EnumEntity
	{
		public Kind Kind;
		public float X;
		public SmallKind Small;
		public double D;
	}

	[GenerateSoA(allowFieldHierarchyFlattening: false)]
	public struct NestedEnumEntity
	{
		public InnerWithEnum Inner;
		public float X;
	}

	[GenerateSoA(allowFieldHierarchyFlattening: false)]
	public struct SizedEntity
	{
		public InnerWithSize Inner;
		public float X;
	}

	[GenerateSoA]
	public unsafe struct PointerEntity
	{
		public int* Pointer;
		public IntPtr Handle;
		public float X;
	}

	[GenerateSoA]
	public struct GuidEntity
	{
		public Guid Id;
		public int X;
	}

	[GenerateSoA(GenerateNativeContainer = true)]
	public struct OnlyFlagsEntity
	{
		public bool A;
		public bool B;
	}

	/// <summary>Types of other assemblies, where the layout is only in the metadata.</summary>
	[GenerateSoA(GenerateNativeContainer = true)]
	public struct OtherTypesEntity
	{
		public UnityEngine.Color32 Color;
		public v128 Vector;
		public DateTime Time;
		public decimal Number;
		public byte Last;
	}

	/// <summary>
	/// Every array must lie inside the container's block, apart from the others: the generator once took unknown types
	/// for empty ones. The tests only compare addresses, because writing would damage other memory.
	/// </summary>
	public unsafe class FieldTypeTests
	{
		private const int Capacity = 64;

		[Test]
		public void Enums_HaveTheirOwnMemory()
		{
			using var soa = new UnsafeEnumEntitySoA(Capacity, Allocator.Persistent);

			AssertArrays(soa.ByteSize, Of(soa.KindPtr), Of(soa.XPtr), Of(soa.SmallPtr), Of(soa.DPtr));
		}

		[Test]
		public void StructWithAnEnum_HasItsOwnMemory()
		{
			using var soa = new UnsafeNestedEnumEntitySoA(Capacity, Allocator.Persistent);

			AssertArrays(soa.ByteSize, Of(soa.InnerPtr), Of(soa.XPtr));
		}

		[Test]
		public void StructWithAnExplicitSize_HasItsOwnMemory()
		{
			using var soa = new UnsafeSizedEntitySoA(Capacity, Allocator.Persistent);

			AssertArrays(soa.ByteSize, Of(soa.InnerPtr), Of(soa.XPtr));
		}

		[Test]
		public void Pointers_HaveTheirOwnMemory()
		{
			using var soa = new UnsafePointerEntitySoA(Capacity, Allocator.Persistent);

			AssertArrays(soa.ByteSize, ((long)soa.PointerPtr, sizeof(int*)), Of(soa.HandlePtr), Of(soa.XPtr));
		}

		[Test]
		public void Guids_HaveTheirOwnMemory()
		{
			using var soa = new UnsafeGuidEntitySoA(Capacity, Allocator.Persistent);

			AssertArrays(soa.ByteSize, Of(soa.IdPtr), Of(soa.XPtr));
		}

		[Test]
		public void TypesOfOtherAssemblies_HaveTheirOwnMemory()
		{
			using var soa = new UnsafeOtherTypesEntitySoA(Capacity, Allocator.Persistent);

			AssertArrays(soa.ByteSize, Of(soa.ColorPtr), Of(soa.VectorPtr), Of(soa.TimePtr), Of(soa.NumberPtr), Of(soa.LastPtr));
		}

		[Test]
		public void TypesOfOtherAssemblies_KeepTheirValues_WhenTheCapacityChanges()
		{
			using var soa = new NativeOtherTypesEntitySoA(3, Allocator.Persistent, NativeArrayOptions.ClearMemory);
			var time = new DateTime(2026, 12, 28);

			for (int i = 0; i < 3; i++)
			{
				NativeArray<DateTime> times = soa.Time;
				NativeArray<decimal> numbers = soa.Number;
				NativeArray<byte> last = soa.Last;
				times[i] = time.AddDays(i);
				numbers[i] = 1.5m + i;
				last[i] = (byte)(7 + i);
			}

			soa.SetCapacity(100);

			for (int i = 0; i < 3; i++)
			{
				Assert.AreEqual(time.AddDays(i), soa.Time[i]);
				Assert.AreEqual(1.5m + i, soa.Number[i]);
				Assert.AreEqual(7 + i, soa.Last[i]);
			}
		}

		[Test]
		public void OnlyFlags_KeepTheirValues_WhenTheCapacityChanges()
		{
			using var soa = new NativeOnlyFlagsEntitySoA(100, Allocator.Persistent, NativeArrayOptions.ClearMemory);
			soa.ABitArray.Set(99, true);
			soa.BBitArray.Set(5, true);

			soa.SetCapacity(1000);

			Assert.IsTrue(soa.ABitArray.IsSet(99));
			Assert.IsFalse(soa.ABitArray.IsSet(5));
			Assert.IsTrue(soa.BBitArray.IsSet(5));
			Assert.AreEqual(1, soa.BBitArray.CountBits(0, 100));
		}

		private static (long Address, int Size) Of<T>(T* array) where T : unmanaged => ((long)array, sizeof(T));

		private static void AssertArrays(long byteSize, params (long Address, int Size)[] arrays)
		{
			(long Address, int Size)[] sorted = arrays.OrderBy(array => array.Address).ToArray();
			long blockEnd = sorted[0].Address + byteSize;

			for (int i = 0; i < sorted.Length; i++)
			{
				long end = sorted[i].Address + (long)sorted[i].Size * Capacity;
				long limit = i + 1 < sorted.Length ? sorted[i + 1].Address : blockEnd;

				Assert.LessOrEqual(end, limit, $"array {i} of {sorted.Length} ends {end - limit} bytes after its memory");
			}
		}
	}
}
