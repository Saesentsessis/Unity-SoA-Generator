#if ENABLE_UNITY_COLLECTIONS_CHECKS
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.DOD.SoA
{
	/// <summary>
	/// One safety handle of a generated container with <c>SafetyHandlePerArray</c>. Used by generated code.
	/// </summary>
	/// <remarks>
	/// The job system tracks one handle per native container and finds it by the name of its field, so every handle
	/// sits in a native container of its own. Containers keep them behind each other, so they are handled like an array.
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	[NativeContainer]
	[StructLayout(LayoutKind.Sequential)]
	public unsafe struct SoASafetyHandle
	{
		internal AtomicSafetyHandle m_Safety;

		public static void Create(SoASafetyHandle* handles, int count)
		{
			for (int i = 0; i < count; i++)
			{
				handles[i].m_Safety = AtomicSafetyHandle.Create();
				AtomicSafetyHandle.SetAllowReadOrWriteAccess(handles[i].m_Safety, true);
			}
		}

		/// <summary>
		/// Makes every array handed out so far throw on access, because the memory behind it is about to move.
		/// Changes nothing if a job still uses one of them.
		/// </summary>
		public static void CheckWriteAndInvalidateViews(SoASafetyHandle* handles, int count)
		{
			for (int i = 0; i < count; i++)
				AtomicSafetyHandle.CheckWriteAndThrow(handles[i].m_Safety);

			for (int i = 0; i < count; i++)
				AtomicSafetyHandle.CheckWriteAndBumpSecondaryVersion(handles[i].m_Safety);
		}

		/// <summary>
		/// Releases nothing if a job still uses one of the arrays.
		/// </summary>
		public static void CheckDeallocateAndRelease(SoASafetyHandle* handles, int count)
		{
			for (int i = 0; i < count; i++)
				AtomicSafetyHandle.CheckDeallocateAndThrow(handles[i].m_Safety);

			Release(handles, count);
		}

		public static void Release(SoASafetyHandle* handles, int count)
		{
			for (int i = 0; i < count; i++)
			{
				AtomicSafetyHandle.Release(handles[i].m_Safety);
				handles[i] = default;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public readonly void CheckRead() => AtomicSafetyHandle.CheckReadAndThrow(m_Safety);

		/// <summary>
		/// The handle for an array handed out: jobs and accesses are tracked through it as well, and it ends with
		/// <see cref="CheckWriteAndInvalidateViews"/>.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public readonly AtomicSafetyHandle AsView()
		{
			AtomicSafetyHandle view = m_Safety;
			AtomicSafetyHandle.UseSecondaryVersion(ref view);
			return view;
		}
	}
}
#endif
