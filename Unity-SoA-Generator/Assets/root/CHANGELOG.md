# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.1.0] - 2026-12-28

### Added

- `SafetyHandlePerArray` for `[GenerateSoA]`: gives every array of the native container its own `AtomicSafetyHandle`, so jobs that use different arrays of one container can run at the same time. Off by default.
- Compile errors `SOA001` to `SOA006` for structs that can't have a container: unsupported fields, generic structs, and names that are already taken. Before, they broke the generated code, or removed every container of the assembly.
- `SoABitArray`, the flags of a native container. It has the methods of `NativeBitArray`.
- Support for enums, pointers, `Guid`, `DateTime` and other system types, auto-properties, and fields named like a C# keyword.
- The sample can be imported in the Package Manager.

### Changed

- Flags of native containers are a `SoABitArray` instead of a `NativeBitArray`, because Unity allocates memory for every `NativeBitArray` made from existing data and can't free it on every version.
  - **Migration:** replace `NativeBitArray` with `SoABitArray` where your code names the type. Method calls stay the same.
- Arrays fetched before `SetCapacity`, or before a job that writes to the whole container, throw when used. Before, they accessed freed memory.
- `Length` of a native container's flags is the container's capacity, no longer rounded up to a multiple of 64.
- Containers with flags need memory aligned to 8 bytes in `ConvertExistingDataToSoA`, and `MaxCapacity` no longer depends on the element size.
- Structs with overlapping fields (`LayoutKind.Explicit`) keep one array instead of being split.

- Raised `com.saesentsessis.unity-collections-specialized` dependency from 0.2.0 to 0.4.0, which renamed its namespace and assembly from `Unity.Collections.Specialized` to `Saesentsessis.Collections`. The runtime assembly and the generated code use the new names.
  - **Migration:** the generator's own API is unchanged. If your code uses Unity Collections Specialized directly, replace `using Unity.Collections.Specialized;` with `using Saesentsessis.Collections;`, and the assembly name in assembly definitions that reference it by name.
- `Dispose(JobHandle)` of native containers throws if the given dependency misses a job that uses the container, like Unity's own containers. Before, the memory was freed while that job was still running. Disposing the container again afterwards throws as well.

### Fixed

- Memory corruption: enums, pointers, system types, empty structs and structs with a declared size were counted with the wrong size, so their arrays overlapped or ended behind the container's memory.
- Containers in different namespaces can have the same name, and structs nested in a class work next to others of the same name with `StructName`.
- Structs with only `bool` fields, `partial` structs with attributes on several parts, and attribute arguments that don't compile yet no longer stop the generator.
- `Allocator.Temp`: containers use Unity's safety handle for temporary memory. Before, every container that wasn't disposed leaked one, and jobs accepted the container and its arrays. Unity's check for arrays taken from a `Temp` container can still miss one, as with `NativeList.AsArray`.
- Reading a flag of a native container allocated 64 bytes that were never freed.
- Containers with flags can be larger than 2 GB.
- `Get{Field}(index)` of native containers checks the index.
- Compile errors in projects with `com.saesentsessis.unity-collections-specialized` 0.4.0 or newer.
- Bit arrays of native containers reported eight times their real length, so a loop up to `Length` wrote past the end of the container's memory.
- Native containers never freed the small block that describes them, and `Dispose(JobHandle)` never released the safety handle.
- SoA Preview window: the button that shows a struct's script was blank on Unity 2022.3, and texts covered each other in narrow windows.
- Installer: installs without the Unity Test Framework, and in projects that already have an OpenUPM registry under another name.

## [1.0.2] - 2026-08-05

### Added

- `UnsafeXXXSoA.ConvertExistingDataToSoA(void*, int, AllocatorManager.AllocatorHandle)`: reinterprets an existing buffer as an SoA view without copying, similar to how `NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray` works. Pass `Allocator.None` for a non-owning view, or a deallocating handle to transfer buffer ownership.
- `UnsafeXXXSoA.GetRequiredByteSize(int)`: the number of bytes a buffer must span to back a given capacity.
- `SoAUnsafeUtility` static class, holding the shared conversion argument checks and a generic `GetRequiredByteSize<T>` for code that is generic over container type.

### Changed

- `UnsafeXXXSoA.Alignment` constant is now public, so callers can align their own buffers.
- Runtime assembly now references `Unity.Collections.Specialized`.

## [1.0.1] - 2026-07-18

### Changed

- Raised `com.saesentsessis.unity-collections-specialized` dependency from 0.1.1 to 0.2.0.

## [1.0.0] - 2026-07-03

### Added

- Initial release of the Unity package.
- Added core functionality for Structure of Arrays code generation:
  - Native Container generation for safe context. 
  - Nested struct flattening to remove any memory paddings providing zero wasted memory.
  - Generation of accessor methods to retrieve flattened entries.
  - Boolean field bit-packing to reduce memory consumption up to 87,5%.
- Included documentation and example usage.
- Editor window to preview generated SoA information.

[1.1.0]: https://github.com/Saesentsessis/Unity-SoA-Generator/compare/1.0.2...1.1.0
[1.0.2]: https://github.com/Saesentsessis/Unity-SoA-Generator/compare/1.0.1...1.0.2
[1.0.1]: https://github.com/Saesentsessis/Unity-SoA-Generator/compare/1.0.0...1.0.1
[1.0.0]: https://github.com/Saesentsessis/Unity-SoA-Generator/releases/tag/1.0.0