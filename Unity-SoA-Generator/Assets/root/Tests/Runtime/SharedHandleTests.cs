using System;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace Saesentsessis.DOD.SoA.Tests
{
	/// <summary>Containers with one safety handle for all their arrays, the default.</summary>
	public class SharedHandleTests
	{
		[Test]
		public void Container_WithTempMemory_Works()
		{
			var container = new NativeFlaggedEntitySoA(16, Allocator.Temp, NativeArrayOptions.ClearMemory);
			NativeArray<float> speeds = container.Speed;
			speeds[15] = 2f;
			container.SetCapacity(64);

			Assert.AreEqual(2f, container.Speed[15]);
			container.Dispose();
		}

		[Test]
		public void Container_WithTempMemory_WorksInABurstJob()
		{
			using var result = new NativeReference<float>(Allocator.TempJob);

			new TempContainerJob { Result = result }.Schedule().Complete();

			Assert.AreEqual(5f, result.Value);
		}

		[BurstCompile]
		private struct TempContainerJob : IJob
		{
			public NativeReference<float> Result;

			public void Execute()
			{
				var container = new NativeFlaggedEntitySoA(16, Allocator.Temp, NativeArrayOptions.ClearMemory);
				NativeArray<float> speeds = container.Speed;
				speeds[3] = 5f;
				container.SetCapacity(100);
				Result.Value = container.Speed[3];
				container.Dispose();
			}
		}

		[Test]
		public void Array_AfterAJobOnIt_StaysValid([Values] bool handlePerArray)
		{
			using var shared = new NativeFlaggedEntitySoA(16, Allocator.TempJob, NativeArrayOptions.ClearMemory);
			using var perArray = new NativePerArrayEntitySoA(16, Allocator.TempJob, NativeArrayOptions.ClearMemory);
			NativeArray<float> array = handlePerArray ? perArray.Speed : shared.Speed;

			new WriteJob { Values = array }.Schedule().Complete();

			Assert.AreEqual(3f, array[0]);
			Assert.AreEqual(3f, handlePerArray ? perArray.Speed[0] : shared.Speed[0]);
		}

		private struct WriteJob : IJob
		{
			public NativeArray<float> Values;

			public void Execute() => Values[0] = 3f;
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		[Test]
		public void Array_FetchedBeforeSetCapacity_Throws()
		{
			using var container = new NativeFlaggedEntitySoA(16, Allocator.Persistent, NativeArrayOptions.ClearMemory);
			NativeArray<float> before = container.Speed;

			container.SetCapacity(1024);

			Assert.Throws<ObjectDisposedException>(() => Read(before));
			Assert.AreEqual(0f, container.Speed[0]);
		}

		[Test]
		public void Flags_FetchedBeforeSetCapacity_Throw()
		{
			using var container = new NativeFlaggedEntitySoA(16, Allocator.Persistent, NativeArrayOptions.ClearMemory);
			SoABitArray before = container.IsActiveBitArray;

			container.SetCapacity(1024);

			Assert.Throws<ObjectDisposedException>(() => before.IsSet(0));
		}

		[Test]
		public void Array_FetchedBeforeAJobThatMayResizeTheContainer_Throws([Values] bool handlePerArray)
		{
			using var shared = new NativeFlaggedEntitySoA(16, Allocator.TempJob, NativeArrayOptions.ClearMemory);
			using var perArray = new NativePerArrayEntitySoA(16, Allocator.TempJob, NativeArrayOptions.ClearMemory);
			NativeArray<float> before = handlePerArray ? perArray.Speed : shared.Speed;

			if (handlePerArray)
				new ResizePerArrayJob { Container = perArray }.Schedule().Complete();
			else
				new ResizeSharedJob { Container = shared }.Schedule().Complete();

			Assert.AreEqual(1024, handlePerArray ? perArray.Capacity : shared.Capacity);
			Assert.Throws<ObjectDisposedException>(() => Read(before));
		}

		[Test]
		public void TempContainers_DontAffectEachOther()
		{
			var first = new NativeFlaggedEntitySoA(16, Allocator.Temp, NativeArrayOptions.ClearMemory);
			var second = new NativeFlaggedEntitySoA(16, Allocator.Temp, NativeArrayOptions.ClearMemory);
			NativeArray<float> ofFirst = first.Speed;
			NativeArray<float> ofSecond = second.Speed;

			first.SetCapacity(1024);
			Assert.Throws<ObjectDisposedException>(() => Read(ofFirst));
			Assert.AreEqual(0f, ofSecond[0]);

			first.Dispose();
			Assert.AreEqual(0f, ofSecond[0]);
			second.Dispose();
		}

		private struct ResizeSharedJob : IJob
		{
			public NativeFlaggedEntitySoA Container;

			public void Execute() => Container.SetCapacity(1024);
		}

		private struct ResizePerArrayJob : IJob
		{
			public NativePerArrayEntitySoA Container;

			public void Execute() => Container.SetCapacity(1024);
		}

		// Only the container itself: for its arrays Unity's check is not reliable (a few in 10,000 get through), the same
		// as for NativeList.AsArray, because they end with a resize and such handles hide that the memory is Temp
		[Test]
		public void TempContainer_CantBeUsedInAJob([Values] bool handlePerArray)
		{
			var shared = new NativeFlaggedEntitySoA(16, Allocator.Temp, NativeArrayOptions.ClearMemory);
			var perArray = new NativePerArrayEntitySoA(16, Allocator.Temp, NativeArrayOptions.ClearMemory);

			var exception = Assert.Throws<InvalidOperationException>(() =>
			{
				if (handlePerArray)
					new ResizePerArrayJob { Container = perArray }.Schedule().Complete();
				else
					new ResizeSharedJob { Container = shared }.Schedule().Complete();
			});

			StringAssert.Contains("Temp memory", exception.Message);
		}

		[Test]
		public void UniformAccessor_PastTheEnd_Throws()
		{
			using var container = new NativeNestedPaddedSoA(16, Allocator.Persistent, NativeArrayOptions.ClearMemory);

			Assert.Throws<IndexOutOfRangeException>(() => container.GetInner(16));
			Assert.Throws<IndexOutOfRangeException>(() => container.GetInner(-1));
		}

		private static float Read(NativeArray<float> array) => array[0];
#endif
	}
}
