using System;
using NUnit.Framework;
using Saesentsessis.DOD.SoA.CodeGen;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace Saesentsessis.DOD.SoA.Tests
{
	[GenerateSoA(GenerateNativeContainer = true, SafetyHandlePerArray = true)]
	public struct PerArrayEntity
	{
		public float Speed;
		public int Score;
		[GenerateSoAUniformAccessor]
		public InnerPadded Inner;
		public bool IsActive;
		public bool IsVisible;
	}

	/// <summary>
	/// Containers with a safety handle per array. What depends on the collections checks is only tested where they exist:
	/// not in release players.
	/// </summary>
	public class SafetyHandlePerArrayTests
	{
		private const int Capacity = 1024;

		private NativePerArrayEntitySoA _container;

		[SetUp]
		public void SetUp() =>
			_container = new NativePerArrayEntitySoA(Capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);

		[TearDown]
		public void TearDown()
		{
			if (_container.IsCreated)
				_container.Dispose();
		}

		[Test]
		public void Arrays_WrittenInJobsAtTheSameTime_KeepTheirValues()
		{
			JobHandle speeds = new FillSpeeds { Speeds = _container.Speed }.Schedule(Capacity, 64);
			JobHandle scores = new FillScores { Scores = _container.Score }.Schedule(Capacity, 64);
			JobHandle.CombineDependencies(speeds, scores).Complete();

			Assert.AreEqual(1000f, _container.Speed[1000]);
			Assert.AreEqual(2000, _container.Score[1000]);
		}

		[Test]
		public void Flags_WrittenInJobsAtTheSameTime_KeepTheirValues()
		{
			JobHandle active = new SetEverySecondFlag { Flags = _container.IsActiveBitArray, First = 0 }.Schedule();
			JobHandle visible = new SetEverySecondFlag { Flags = _container.IsVisibleBitArray, First = 1 }.Schedule();
			JobHandle.CombineDependencies(active, visible).Complete();

			Assert.IsTrue(_container.IsActiveBitArray.IsSet(10));
			Assert.IsFalse(_container.IsActiveBitArray.IsSet(11));
			Assert.IsFalse(_container.IsVisibleBitArray.IsSet(10));
			Assert.IsTrue(_container.IsVisibleBitArray.IsSet(11));
		}

		[Test]
		public void Container_InAJob_ReadsAndWritesEveryArray()
		{
			new WriteContainer { Container = _container }.Schedule().Complete();

			Assert.AreEqual(1.5f, _container.Speed[3]);
			Assert.AreEqual(7, _container.Score[3]);
			Assert.IsTrue(_container.IsActiveBitArray.IsSet(3));
			Assert.AreEqual(Capacity, _container.Capacity);
		}

		[Test]
		public void UniformAccessor_AfterWritingItsArrays_ReturnsTheStruct()
		{
			NativeArray<int> values = _container.Inner_Value;
			NativeArray<byte> tags = _container.Inner_Tag;
			values[5] = 42;
			tags[5] = 7;

			InnerPadded inner = _container.GetInner(5);

			Assert.AreEqual(42, inner.Value);
			Assert.AreEqual(7, inner.Tag);
		}

		[Test]
		public void SetCapacity_KeepsTheValues()
		{
			NativeArray<int> scores = _container.Score;
			scores[10] = 99;

			_container.SetCapacity(Capacity * 4);

			Assert.AreEqual(99, _container.Score[10]);
			Assert.AreEqual(Capacity * 4, _container.Score.Length);
		}

		[Test]
		public void SetCapacity_InAJob_KeepsTheValues()
		{
			NativeArray<int> scores = _container.Score;
			scores[10] = 99;

			new Resize { Container = _container, Capacity = Capacity * 4 }.Schedule().Complete();

			Assert.AreEqual(Capacity * 4, _container.Score.Length);
			Assert.AreEqual(99, _container.Score[10]);
		}

		[Test]
		public void Dispose_AfterAJob_ReleasesTheContainer()
		{
			JobHandle job = new FillScores { Scores = _container.Score }.Schedule(Capacity, 64);

			_container.Dispose(job).Complete();

			Assert.IsFalse(_container.IsCreated);
		}

		[Test]
		public void Dispose_OfADefaultContainer_DoesNothing()
		{
			Assert.DoesNotThrow(() => default(NativePerArrayEntitySoA).Dispose());
			Assert.DoesNotThrow(() => default(NativePerArrayEntitySoA).Dispose(default(JobHandle)).Complete());
			Assert.DoesNotThrow(() => default(NativeFlaggedEntitySoA).Dispose());
			Assert.DoesNotThrow(() => default(NativeFlaggedEntitySoA).Dispose(default(JobHandle)).Complete());
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		// Like NativeList
		[Test]
		public void Dispose_Twice_Throws([Values] bool handlePerArray, [Values] bool inAJob)
		{
			var shared = new NativeFlaggedEntitySoA(Capacity, Allocator.TempJob);

			if (inAJob)
			{
				shared.Dispose(default(JobHandle)).Complete();
				_container.Dispose(default(JobHandle)).Complete();
			}
			else
			{
				shared.Dispose();
				_container.Dispose();
			}

			Assert.Throws<ObjectDisposedException>(() => { if (handlePerArray) _container.Dispose(); else shared.Dispose(); });
			Assert.Throws<ObjectDisposedException>(() => { if (handlePerArray) _container.Dispose(default(JobHandle)); else shared.Dispose(default(JobHandle)); });
		}

		[Test]
		public void SharedHandle_ArraysWrittenInJobsAtTheSameTime_Throws()
		{
			using var shared = new NativeSimpleEntitySoA(Capacity, Allocator.Persistent);
			NativeArray<float> health = shared.Health;
			NativeArray<int> ids = shared.Id;
			JobHandle job = new FillSpeeds { Speeds = health }.Schedule(Capacity, 64);

			Assert.Throws<InvalidOperationException>(() => new FillScores { Scores = ids }.Schedule(Capacity, 64));

			job.Complete();
		}

		[Test]
		public void SharedHandle_DisposeJob_MakesArraysInvalid()
		{
			var shared = new NativeSimpleEntitySoA(Capacity, Allocator.Persistent);
			NativeArray<int> ids = shared.Id;
			JobHandle job = new FillScores { Scores = ids }.Schedule(Capacity, 64);

			Assert.Throws<InvalidOperationException>(() => shared.Dispose(default(JobHandle)));
			JobHandle dispose = shared.Dispose(job);

			Assert.IsFalse(shared.IsCreated);
			Assert.Throws<ObjectDisposedException>(() => Read(ids));
			dispose.Complete();
		}

		[Test]
		public void SameArray_WrittenInTwoJobs_Throws()
		{
			JobHandle job = new FillScores { Scores = _container.Score }.Schedule(Capacity, 64);

			Assert.Throws<InvalidOperationException>(
				() => new FillScores { Scores = _container.Score }.Schedule(Capacity, 64));
			Assert.DoesNotThrow(() => new FillScores { Scores = _container.Score }.Schedule(Capacity, 64, job).Complete());
		}

		[Test]
		public void SameFlags_WrittenInTwoJobs_Throws()
		{
			JobHandle job = new SetEverySecondFlag { Flags = _container.IsActiveBitArray }.Schedule();

			Assert.Throws<InvalidOperationException>(
				() => new SetEverySecondFlag { Flags = _container.IsActiveBitArray }.Schedule());

			job.Complete();
		}

		[Test]
		public void Array_ReadDuringAJobOnAnother_OnlyTheJobsArrayThrows()
		{
			JobHandle job = new FillScores { Scores = _container.Score }.Schedule(Capacity, 64);

			Assert.DoesNotThrow(() => Read(_container.Speed));
			Assert.DoesNotThrow(() => _container.GetInner(0));
			Assert.AreEqual(Capacity, _container.Capacity);
			Assert.Throws<InvalidOperationException>(() => Read(_container.Score));

			job.Complete();
			Assert.DoesNotThrow(() => Read(_container.Score));
		}

		[Test]
		public void UniformAccessor_DuringAJobOnOneOfItsArrays_Throws()
		{
			JobHandle job = new FillScores { Scores = _container.Inner_Value }.Schedule(Capacity, 64);

			Assert.Throws<InvalidOperationException>(() => _container.GetInner(0));

			job.Complete();
		}

		[Test]
		public void Container_InAJobNextToAJobOnOneArray_Throws()
		{
			JobHandle job = new FillScores { Scores = _container.Score }.Schedule(Capacity, 64);

			Assert.Throws<InvalidOperationException>(() => new WriteContainer { Container = _container }.Schedule());
			Assert.Throws<InvalidOperationException>(() => new ReadContainer { Container = _container }.Schedule());

			job.Complete();
		}

		[Test]
		public void ReadOnlyContainer_InTwoJobs_RunsAndBlocksWriting()
		{
			JobHandle first = new ReadContainer { Container = _container }.Schedule();
			JobHandle second = new ReadContainer { Container = _container }.Schedule();

			Assert.DoesNotThrow(() => Read(_container.Score));
			Assert.Throws<InvalidOperationException>(() => Write(_container.Score));

			JobHandle.CombineDependencies(first, second).Complete();
		}

		[Test]
		public void Container_DuringAJobThatMayResizeIt_CannotBeRead()
		{
			JobHandle job = new WriteContainer { Container = _container }.Schedule();

			Assert.Throws<InvalidOperationException>(() => _ = _container.Capacity);
			Assert.Throws<InvalidOperationException>(() => _ = _container.Speed);

			job.Complete();
		}

		[Test]
		public void SetCapacity_DuringAJobOnOneArray_ThrowsAndChangesNothing()
		{
			NativeArray<float> speeds = _container.Speed;
			JobHandle job = new FillScores { Scores = _container.Score }.Schedule(Capacity, 64);

			Assert.Throws<InvalidOperationException>(() => _container.SetCapacity(Capacity * 4));
			Assert.AreEqual(Capacity, _container.Capacity);
			Assert.DoesNotThrow(() => Read(speeds));

			job.Complete();
		}

		[Test]
		public void SetCapacity_MakesEarlierArraysInvalid()
		{
			NativeArray<int> scores = _container.Score;
			SoABitArray flags = _container.IsActiveBitArray;

			_container.SetCapacity(Capacity * 4);

			Assert.Throws<ObjectDisposedException>(() => Read(scores));
			Assert.Throws<ObjectDisposedException>(() => flags.IsSet(0));
		}

		[Test]
		public void Dispose_DuringAJobOnOneArray_ThrowsAndKeepsTheContainer()
		{
			JobHandle job = new FillScores { Scores = _container.Score }.Schedule(Capacity, 64);

			Assert.Throws<InvalidOperationException>(() => _container.Dispose());
			job.Complete();

			Assert.AreEqual(2, _container.Score[1]);
		}

		[Test]
		public void DisposeJob_WithoutTheJobItMustWaitFor_Throws()
		{
			JobHandle job = new FillScores { Scores = _container.Score }.Schedule(Capacity, 64);

			Assert.Throws<InvalidOperationException>(() => _container.Dispose(default(JobHandle)));

			job.Complete();
			Assert.AreEqual(2, _container.Score[1]);
		}

		[Test]
		public void Dispose_MakesArraysAndCopiesInvalid([Values] bool inAJob)
		{
			NativePerArrayEntitySoA copy = _container;
			NativeArray<int> scores = _container.Score;

			if (inAJob)
				_container.Dispose(default(JobHandle)).Complete();
			else
				_container.Dispose();

			Assert.Throws<ObjectDisposedException>(() => Read(scores));
			Assert.Throws<ObjectDisposedException>(() => Read(copy.Score));
			Assert.Throws<ObjectDisposedException>(() => copy.Dispose());
		}
#endif

		private static T Read<T>(NativeArray<T> array) where T : struct => array[0];

		private static void Write<T>(NativeArray<T> array) where T : struct => array[0] = default;

		[BurstCompile]
		private struct FillSpeeds : IJobParallelFor
		{
			[WriteOnly] public NativeArray<float> Speeds;

			public void Execute(int index) => Speeds[index] = index;
		}

		[BurstCompile]
		private struct FillScores : IJobParallelFor
		{
			[WriteOnly] public NativeArray<int> Scores;

			public void Execute(int index) => Scores[index] = index * 2;
		}

		[BurstCompile]
		private struct SetEverySecondFlag : IJob
		{
			public SoABitArray Flags;
			public int First;

			public void Execute()
			{
				for (int i = First; i < Flags.Length; i += 2)
					Flags.Set(i, true);
			}
		}

		[BurstCompile]
		private struct WriteContainer : IJob
		{
			public NativePerArrayEntitySoA Container;

			public void Execute()
			{
				NativeArray<float> speeds = Container.Speed;
				NativeArray<int> scores = Container.Score;
				SoABitArray flags = Container.IsActiveBitArray;

				speeds[3] = 1.5f;
				scores[3] = Container.Capacity == Capacity ? 7 : -1;
				flags.Set(3, true);
			}
		}

		[BurstCompile]
		private struct Resize : IJob
		{
			public NativePerArrayEntitySoA Container;
			public int Capacity;

			public void Execute() => Container.SetCapacity(Capacity);
		}

		[BurstCompile]
		private struct ReadContainer : IJob
		{
			[ReadOnly] public NativePerArrayEntitySoA Container;

			public void Execute() => _ = Container.Score[0] + Container.GetInner(0).Value;
		}
	}
}
