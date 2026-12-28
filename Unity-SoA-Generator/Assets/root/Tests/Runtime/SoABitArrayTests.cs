using System;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.Profiling;
#endif

namespace Saesentsessis.DOD.SoA.Tests
{
	public class SoABitArrayTests
	{
		private const int Capacity = 200;

		private NativeFlaggedEntitySoA _container;

		[SetUp]
		public void SetUp() =>
			_container = new NativeFlaggedEntitySoA(Capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);

		[TearDown]
		public void TearDown() => _container.Dispose();

		[Test]
		public void Length_IsTheCapacity()
		{
			Assert.AreEqual(Capacity, _container.IsActiveBitArray.Length);
			Assert.IsTrue(_container.IsActiveBitArray.IsCreated);
		}

		[Test]
		public void Bits_AreSetTestedAndCounted()
		{
			SoABitArray flags = _container.IsActiveBitArray;
			flags.SetBits(10, true, 100);
			flags.Set(50, false);
			flags.SetBits(150, 0b101ul, 3);

			Assert.AreEqual(99, flags.CountBits(0, 150));
			Assert.IsTrue(flags.TestAll(10, 40));
			Assert.IsFalse(flags.TestAll(10, 41));
			Assert.IsTrue(flags.TestAny(0, 11));
			Assert.IsTrue(flags.TestNone(0, 10));
			Assert.AreEqual(0b101ul, flags.GetBits(150, 3));
			Assert.AreEqual(110, flags.Find(51, 20));
			Assert.AreEqual(0, _container.IsVisibleBitArray.CountBits(0, Capacity));

			flags.Clear();
			Assert.IsTrue(flags.TestNone(0, Capacity));
		}

		[Test]
		public void Copy_FromTheOtherFlags()
		{
			SoABitArray source = _container.IsActiveBitArray;
			SoABitArray target = _container.IsVisibleBitArray;
			source.SetBits(3, true, 70);

			target.Copy(100, ref source, 3, 70);

			Assert.IsTrue(target.TestAll(100, 70));
			Assert.AreEqual(70, target.CountBits(0, Capacity));
		}

		[Test]
		public void AsNativeArray_CoversWholeBlocks()
		{
			_container.IsActiveBitArray.Set(199, true);
			NativeArray<ulong> blocks = _container.IsActiveBitArray.AsNativeArray<ulong>();

			Assert.AreEqual(4, blocks.Length);
			Assert.AreEqual(1ul << (199 - 192), blocks[3]);
		}

		[Test]
		public void Flags_InABurstJob()
		{
			new SetEveryThird { Flags = _container.IsActiveBitArray }.Schedule().Complete();

			Assert.AreEqual(67, _container.IsActiveBitArray.CountBits(0, Capacity));
			Assert.IsTrue(_container.IsActiveBitArray.IsSet(198));
		}

#if UNITY_EDITOR || DEVELOPMENT_BUILD
		[Test]
		public void Reading_AllocatesNothing()
		{
			const int count = 100_000;
			int set = _container.IsActiveBitArray.IsSet(0) ? 1 : 0;
			long before = Profiler.GetTotalAllocatedMemoryLong();

			for (int i = 0; i < count; i++)
				set += _container.IsActiveBitArray.IsSet(i % Capacity) ? 1 : 0;

			// A NativeBitArray would have taken 64 bytes per read. Something else may allocate meanwhile.
			Assert.Less(Profiler.GetTotalAllocatedMemoryLong() - before, count * 8L);
			Assert.AreEqual(0, set);
		}
#endif

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		[Test]
		public void Bit_PastTheEnd_Throws() =>
			Assert.Throws<ArgumentException>(() => _container.IsActiveBitArray.IsSet(Capacity));

		[Test]
		public void Flags_AfterDispose_Throw()
		{
			var container = new NativeFlaggedEntitySoA(16, Allocator.Persistent, NativeArrayOptions.ClearMemory);
			SoABitArray flags = container.IsActiveBitArray;

			container.Dispose();

			Assert.Throws<ObjectDisposedException>(() => flags.IsSet(0));
		}
#endif

		[BurstCompile]
		private struct SetEveryThird : IJob
		{
			public SoABitArray Flags;

			public void Execute()
			{
				for (int i = 0; i < Flags.Length; i += 3)
					Flags.Set(i, true);
			}
		}
	}

	public class LargeContainerTests
	{
		/// <summary>The memory is reserved but hardly touched, so the test needs little of it.</summary>
		[Test]
		public void ContainerWithFlags_CanBeLargerThan2GB()
		{
			if (IntPtr.Size < 8)
				Assert.Ignore("Needs a 64-bit process");

			const int capacity = 300_000_000;
			using var container = new NativeFlaggedEntitySoA(capacity, Allocator.Persistent);
			Assert.Greater(container.ByteSize, int.MaxValue);

			NativeArray<float> speeds = container.Speed;
			speeds[capacity - 1] = 2f;
			container.IsActiveBitArray.Set(capacity - 1, true);
			container.IsVisibleBitArray.Set(capacity - 1, false);

			Assert.AreEqual(2f, container.Speed[capacity - 1]);
			Assert.IsTrue(container.IsActiveBitArray.IsSet(capacity - 1));
			Assert.IsFalse(container.IsVisibleBitArray.IsSet(capacity - 1));
		}
	}
}
