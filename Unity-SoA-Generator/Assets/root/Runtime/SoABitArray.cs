using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.DOD.SoA
{
	/// <summary>
	/// One bool field of a native container: a bit per element. A view into the container's memory with the methods of
	/// <see cref="NativeBitArray"/>.
	/// </summary>
	/// <remarks>
	/// Not a <see cref="NativeBitArray"/>, because Unity allocates memory for every one it makes from existing data, and
	/// some versions have no way to free it. This view holds nothing, so there is nothing to dispose.
	/// Like every array of the container it ends when the container's capacity changes.
	/// </remarks>
	[NativeContainer]
	[StructLayout(LayoutKind.Sequential)]
	[DebuggerDisplay("Length = {Length}")]
	public unsafe struct SoABitArray
	{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
		internal AtomicSafetyHandle m_Safety;
#endif

		private UnsafeBitArray _bits;

		/// <summary>
		/// Used by generated code, which sets the safety handle afterwards.
		/// </summary>
		public SoABitArray(UnsafeBitArray bits)
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			m_Safety = default;
#endif
			_bits = bits;
		}

		/// <summary>
		/// The number of bits, the same as the container's capacity.
		/// </summary>
		public int Length
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get
			{
				CheckRead();
				return _bits.Length;
			}
		}

		public bool IsCreated
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _bits.IsCreated;
		}

		/// <summary>Sets one bit.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Set(int pos, bool value)
		{
			CheckWrite();
			_bits.Set(pos, value);
		}

		/// <summary>Sets a range of bits to the same value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void SetBits(int pos, bool value, int numBits)
		{
			CheckWrite();
			_bits.SetBits(pos, value, numBits);
		}

		/// <summary>Copies the lowest bits of a value into the array, at most 64.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void SetBits(int pos, ulong value, int numBits = 1)
		{
			CheckWrite();
			_bits.SetBits(pos, value, numBits);
		}

		/// <summary>Sets every bit to 0.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Clear()
		{
			CheckWrite();
			_bits.Clear();
		}

		/// <summary>Whether a bit is 1.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool IsSet(int pos)
		{
			CheckRead();
			return _bits.IsSet(pos);
		}

		/// <summary>Returns up to 64 bits as a number.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong GetBits(int pos, int numBits = 1)
		{
			CheckRead();
			return _bits.GetBits(pos, numBits);
		}

		/// <summary>Finds the first run of <paramref name="numBits"/> zeros from a position on. Returns <c>int.MaxValue</c> if there is none.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int Find(int pos, int numBits)
		{
			CheckRead();
			return _bits.Find(pos, numBits);
		}

		/// <summary>The same within the next <paramref name="count"/> bits.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int Find(int pos, int count, int numBits)
		{
			CheckRead();
			return _bits.Find(pos, count, numBits);
		}

		/// <summary>Whether none of the bits in a range is 1.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TestNone(int pos, int numBits = 1)
		{
			CheckRead();
			return _bits.TestNone(pos, numBits);
		}

		/// <summary>Whether at least one bit in a range is 1.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TestAny(int pos, int numBits = 1)
		{
			CheckRead();
			return _bits.TestAny(pos, numBits);
		}

		/// <summary>Whether all bits in a range are 1.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TestAll(int pos, int numBits = 1)
		{
			CheckRead();
			return _bits.TestAll(pos, numBits);
		}

		/// <summary>Counts the ones in a range.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CountBits(int pos, int numBits = 1)
		{
			CheckRead();
			return _bits.CountBits(pos, numBits);
		}

		/// <summary>
		/// Copies a range of bits within the array. The ranges may overlap, but the result there is undefined.
		/// </summary>
		public void Copy(int dstPos, int srcPos, int numBits)
		{
			CheckWrite();
			_bits.Copy(dstPos, srcPos, numBits);
		}

		/// <summary>
		/// Copies a range of bits from another array.
		/// </summary>
		public void Copy(int dstPos, ref SoABitArray source, int srcPos, int numBits)
		{
			source.CheckRead();
			CheckWrite();
			_bits.Copy(dstPos, ref source._bits, srcPos, numBits);
		}

		/// <summary>
		/// The memory behind the bits as an array, to process many of them at once. It covers whole blocks of 64 bits, so
		/// the last element can hold bits past <see cref="Length"/>. Their values are undefined.
		/// </summary>
		public NativeArray<T> AsNativeArray<T>() where T : unmanaged
		{
			CheckRead();
			var length = _bits.Capacity / (sizeof(T) * 8);
			var array = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<T>(_bits.Ptr, length, Allocator.None);
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			NativeArrayUnsafeUtility.SetAtomicSafetyHandle(ref array, m_Safety);
#endif
			return array;
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void CheckRead()
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			AtomicSafetyHandle.CheckReadAndThrow(m_Safety);
#endif
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void CheckWrite()
		{
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			AtomicSafetyHandle.CheckWriteAndThrow(m_Safety);
#endif
		}
	}
}
