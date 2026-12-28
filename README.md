<div align="center">
    <h1>Unity HPC# SoA Source Generator</h1>

[![OpenUPM](https://img.shields.io/npm/v/com.saesentsessis.unity-soa-generator?label=OpenUPM&registry_uri=https://package.openupm.com&labelColor=333A41 'OpenUPM package')](https://openupm.com/packages/com.saesentsessis.unity-soa-generator/)
[![Unity Editor](https://img.shields.io/badge/Editor-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Editor supported')](https://unity.com/releases/editor/archive)
[![Unity Runtime](https://img.shields.io/badge/Runtime-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Runtime supported')](https://unity.com/releases/editor/archive)
[![Tests Passed](https://github.com/Saesentsessis/Unity-SoA-Generator/actions/workflows/release.yml/badge.svg 'Tests Passed')](https://github.com/Saesentsessis/Unity-SoA-Generator/actions/workflows/release.yml)<br/>
[![Releases](https://img.shields.io/github/release/Saesentsessis/Unity-SoA-Generator.svg)](https://github.com/Saesentsessis/Unity-SoA-Generator/releases)
[![Stars](https://img.shields.io/github/stars/Saesentsessis/Unity-SoA-Generator 'Stars')](https://github.com/Saesentsessis/Unity-SoA-Generator/stargazers)
[![License](https://img.shields.io/github/license/Saesentsessis/Unity-SoA-Generator?label=License&labelColor=333A41)](https://github.com/Saesentsessis/Unity-SoA-Generator/blob/main/LICENSE)

</div>

Turns a C# struct into a Structure of Arrays (SoA) container for Unity's Burst compiler and Job System: one block of
unmanaged memory that holds an array per field.

```C#
[GenerateSoA(GenerateNativeContainer = true)]
public struct PointMass
{
    public float3 Position;
    public float InverseMass;
    public bool IsActive;
}

// Generated: NativePointMassSoA with the arrays Position, InverseMass and IsActiveBitArray
```

## The Problem & The Solution

A loop over an array of structs loads whole structs into the cache, even if it only needs one field. With an array per
field, the loop loads only what it uses, and Burst can process several elements at once. Writing such a container by
hand means pointer arithmetic for every field, and again after every change to the struct.

**This generator writes it for you.** Tag a struct with `[GenerateSoA]`, and the container is there after the next
compile.

## Core Features

- **One allocation per container.** All arrays sit behind each other, ordered so that every one starts aligned.
- **One bit per `bool`.** Flags become bit arrays instead of taking a byte each. Two jobs can write two different flags
  of the same element, because every flag has its own memory.
- **No padding.** Nested structs that contain padding are split into an array per field. A getter can put them together
  again, private and `readonly` fields included.
- **Safe container.** `Native{Name}SoA` hands out `NativeArray<T>`s that the Job System checks like Unity's own
  containers: missing dependencies, freed memory and arrays from before a resize throw an exception.
- **Raw container.** `Unsafe{Name}SoA` hands out plain pointers.
- **Works on memory you already have**, without copying it.
- **Clear errors.** A struct that can't have a container is a compile error with the reason, not broken code.

## Unity-SoA vs. Cysharp's SoA Generator

[StructureOfArraysGenerator](https://github.com/Cysharp/StructureOfArraysGenerator) by Cysharp works in .NET and Unity
and generates a view over a managed `byte[]` with a `Span<T>` per field. Choose it for code that runs outside of Burst
and jobs. This generator is made for them:

|               | Cysharp's generator       | This generator                                                    |
|---------------|---------------------------|-------------------------------------------------------------------|
| **Memory**    | Managed `byte[]`          | Any Unity allocator (`Temp`, `TempJob`, `Persistent`, your own)   |
| **Arrays**    | `Span<T>`                 | `NativeArray<T>` or pointers                                      |
| **`bool`**    | 1 byte                    | 1 bit (optional)                                                  |
| **Jobs**      | -                         | Checked by the Job System, `Dispose(JobHandle)`                   |

## Requirements

- Unity **2022.3** or newer
- [`com.saesentsessis.unity-collections-specialized`](https://github.com/Saesentsessis/Unity-Collections-Specialized) **0.4.0** or newer
- [`com.unity.collections`](https://docs.unity3d.com/Packages/com.unity.collections@latest) **2.1.4** or newer
- [`com.unity.burst`](https://docs.unity3d.com/Packages/com.unity.burst@latest) **1.8.0** or newer

The generated code becomes part of the assembly your struct is in, so that assembly needs:

- **Allow 'unsafe' Code**: in the assembly definition, or in the Player settings for scripts without one
- in an assembly definition, references to `com.saesentsessis.unity-soa-generator.Runtime`, `Saesentsessis.Collections`,
  `Unity.Collections`, `Unity.Burst` and `Unity.Mathematics`

## Installation

### Method 1: OpenUPM (Recommended)

You can install this package via the [OpenUPM](https://openupm.com/) CLI:

```bash
openupm add com.saesentsessis.unity-soa-generator
```

Or manually add the scoped registry to your `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.saesentsessis.unity-collections-specialized": "0.4.0",
    "com.saesentsessis.unity-soa-generator": "1.1.0"
  },
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": [
        "com.saesentsessis"
      ]
    }
  ]
}
```

### Method 2: Unity package installer

1. Download the latest `.unitypackage` from [GitHub Releases page](https://github.com/Saesentsessis/Unity-SoA-Generator/releases).
   - _Direct Link:_ [Unity-SoA-Generator-Installer.unitypackage](https://github.com/Saesentsessis/Unity-SoA-Generator/releases/download/1.1.0/Unity-SoA-Generator-Installer.unitypackage)
2. Import the downloaded package into your Unity project.
3. The installer will automatically configure OpenUPM in your `manifest.json` file and install the package dependencies.

### Method 3: Manual installation

1. Open Unity and navigate to `Window` > `Package Manager`.
2. Click on the `+` icon in the top left corner and select `Add package from git URL...`.
3. Enter the following URL (dependent repository):
   ```
   https://github.com/Saesentsessis/Unity-Collections-Specialized.git?path=Unity-Collections-Specialized/Assets/root
   ```
4. Click Add.
5. Repeat all steps for the actual repository:
   ```
   https://github.com/Saesentsessis/Unity-SoA-Generator.git?path=Unity-SoA-Generator/Assets/root
   ```

You can specify exact release version of this package like this:

```
https://github.com/Saesentsessis/Unity-SoA-Generator.git?path=Unity-SoA-Generator/Assets/root#1.1.0
```

## Quick Start

Tag a struct:

```C#
using Saesentsessis.DOD.SoA.CodeGen;
using Unity.Mathematics;

namespace Game.Simulation
{
    [GenerateSoA(GenerateNativeContainer = true)]
    public struct PointMass
    {
        public float3 Position;
        public float3 PreviousPosition;
        public float3 Velocity;

        public float InverseMass;
        public ushort PhysicalMaterialIndex;

        public bool IsActive;
        public bool IsPinned;
    }
}
```

This generates two containers in the same namespace:

| Container             | Fields                                   | Flags                                  |
|-----------------------|------------------------------------------|----------------------------------------|
| `NativePointMassSoA`  | `NativeArray<float3> Velocity`, ...      | `SoABitArray IsActiveBitArray`, ...    |
| `UnsafePointMassSoA`  | `float3* VelocityPtr`, ...               | `UnsafeBitArray IsActiveBitArray`, ... |

**Window > Saesentsessis > SoA Preview Window** lists every tagged struct with the size of its container.

## Usage Guide

### Safe Usage(`Native Container`)

```C#
var pointMasses = new NativePointMassSoA(10_000, Allocator.TempJob, NativeArrayOptions.ClearMemory);

// Take an array out of the container to work with it
NativeArray<float3> velocities = pointMasses.Velocity;
velocities[0] = new float3(0f, 1f, 0f);

// Flags have the methods of NativeBitArray
pointMasses.IsPinnedBitArray.Set(0, true);
bool isPinned = pointMasses.IsPinnedBitArray.IsSet(0);

// Jobs get the arrays they need
JobHandle gravity = new GravityJob { Velocities = velocities, Gravity = new float3(0f, -9.81f, 0f) }.Schedule();

// Frees the memory after the job
pointMasses.Dispose(gravity);
```

```C#
[BurstCompile]
public struct GravityJob : IJob
{
    public NativeArray<float3> Velocities;
    public float3 Gravity;

    public void Execute()
    {
        for (int i = 0; i < Velocities.Length; i++)
            Velocities[i] += Gravity;
    }
}
```

- **The capacity is fixed until you change it.** The container doesn't count elements and doesn't grow by itself.
  `SetCapacity` keeps the elements and rounds up to a power of two. New elements are uninitialized.
- **Arrays end when the capacity changes**, or when a job that writes to the whole container is scheduled, because it
  may change the capacity. Fetch them again afterwards. An old one throws an `ObjectDisposedException`.
- **Containers with `Allocator.Temp`** work within the current frame on the main thread or inside a job, and can't be
  passed to a job. All `Temp` memory shares one safety handle in Unity, so using a *copy* of a disposed `Temp`
  container isn't noticed. Unity can also miss an *array* of a `Temp` container in a job, as with `NativeList.AsArray`.

> [!NOTE]
> All of these checks need Unity's collections checks: they are on in the Editor and off in normal builds.

### Advanced Usage (Raw Pointers)

```C#
var pointMasses = new UnsafePointMassSoA(10_000, Allocator.Temp, NativeArrayOptions.ClearMemory);

float3* velocities = pointMasses.VelocityPtr;
var gravity = new float3(0f, -9.81f, 0f);

for (int i = 0; i < pointMasses.Capacity; i++)
    velocities[i] += gravity;

pointMasses.Dispose();
```

Nothing checks these pointers. They stop being valid when the capacity changes.

### Reinterpreting Existing Memory

`ConvertExistingDataToSoA` makes a container out of memory you already have, for example from an arena or a native
plugin:

```C#
AllocatorManager.AllocatorHandle allocator = Allocator.Persistent;

long byteSize = UnsafePointMassSoA.GetRequiredByteSize(10_000);
void* buffer = allocator.Allocate((int)byteSize, UnsafePointMassSoA.Alignment, 1);

// Allocator.None: the memory stays yours, and Dispose() leaves it alone.
// With any other allocator the container owns the memory, and Dispose() frees it.
var view = UnsafePointMassSoA.ConvertExistingDataToSoA(buffer, 10_000, Allocator.None);
view.VelocityPtr[0] = new float3(0f, -9.81f, 0f);

AllocatorManager.Free(allocator, buffer);
```

> [!WARNING]
> The memory must have been laid out for exactly this capacity, because the capacity decides where each array starts.
> Don't change the capacity of a container that doesn't own its memory.

## API & Configuration

### `[GenerateSoA]`

| Setting                         | Default | Effect |
|---------------------------------|---------|--------|
| `allowFieldHierarchyFlattening` | `true`  | Splits nested structs that contain padding into an array per field, named `{Outer}_{Inner}`. |
| `allowBooleanBitPacking`        | `true`  | Stores a `bool` as one bit. Otherwise it is an array of `bool`. |
| `StructName`                    | `{Struct}SoA` | Another name. `Unsafe` and `Native` are put in front of it. |
| `StructNamespace`               | the struct's | Another namespace. |
| `GenerateNativeContainer`       | `false` | Generates the safe container as well. |
| `SafetyHandlePerArray`          | `false` | Lets jobs on different arrays run at the same time. See [Safety handle per array](#safety-handle-per-array). |

The containers are `partial`, so you can add your own members to them.

### `[GenerateSoAUniformAccessor]`

Put it on a nested struct that gets split to generate a getter that puts it together again:

```C#
public struct TransformData { public float X; public short Y; }

[GenerateSoA]
public struct SimulationData
{
    [GenerateSoAUniformAccessor]
    public TransformData Transform;
}

// Generated: TransformData GetTransform(int index)
```

A struct without padding isn't split: it already has an array of its own, and no getter. The getter reads every array
of the struct, so use the arrays directly in hot loops.

### Safety handle per array

By default, all arrays of a native container share one safety handle: for the Job System, a job that writes one array
writes all of them, so two jobs on different arrays need a dependency. With `SafetyHandlePerArray = true`, each array is
tracked on its own:

```C#
[GenerateSoA(GenerateNativeContainer = true, SafetyHandlePerArray = true)]
public struct Particle
{
    public float3 Position;
    public float Age;
}

// Both jobs run at the same time, without [NativeDisableContainerSafetyRestriction].
JobHandle move = new MoveJob { Positions = particles.Position }.Schedule(count, 64);
JobHandle age = new AgeJob { Ages = particles.Age }.Schedule(count, 64);
```

- Two jobs that write the same array still need a dependency, and so does a job that gets the whole container.
- `SetCapacity` and `Dispose` need every array to be free.
- Builds without collections checks have no safety handles, so the setting costs nothing there.

## Generated API Surface

Both containers have:

- `Capacity`, `SetCapacity(int)`, `ByteSize`, `DataPtr`, `Allocator`, `IsCreated`
- `Dispose()` and `Dispose(JobHandle)`

`Unsafe{Name}SoA` also has:

- `ElementSize`, `PaddingPerElement`, `FlagCount`, `Alignment`, `MaxCapacity`
- `GetRequiredByteSize(int capacity)`, `ConvertExistingDataToSoA(...)`

`IStructureOfArrays` is their common interface. `SoAUnsafeUtility.GetRequiredByteSize<T>` is for code that is generic over
the container.

`SoABitArray`, the type of the flags in the safe container, has the methods of `NativeBitArray`. It is a type of its own
because Unity allocates memory for every `NativeBitArray` made from existing data. It is a view: don't dispose it.

## Supported Fields

| Field                                               |                                                              |
|-----------------------------------------------------|--------------------------------------------------------------|
| Numbers, `char`, `bool`, enums                      | Yes                                                          |
| Unmanaged structs, also from other assemblies       | Yes                                                          |
| `Guid`, `DateTime` and other unmanaged system types | Yes                                                          |
| Auto-properties                                     | Yes, under the property's name                               |
| Pointers                                            | Raw container only. `IntPtr` works in both.                  |
| Fixed buffers                                       | Inside a nested struct                                       |
| `string`, arrays, classes and other managed types   | No                                                           |
| Generic structs                                     | No as the tagged struct, yes as a field like `Range<float>`  |

What isn't supported is a compile error:

| Code     | Meaning                                                                                        |
|----------|------------------------------------------------------------------------------------------------|
| `SOA001` | A field can't be stored in an array                                                            |
| `SOA002` | The struct is generic or sits in a generic type                                                |
| `SOA003` | Two structs generate the same container, for example two nested structs with the same name. Set `StructName`. |
| `SOA004` | You have a type with the container's name already                                              |
| `SOA005` | A field's name collides with a member of the container, for example `Capacity`                 |
| `SOA006` | `StructName` or `StructNamespace` isn't a valid name                                           |

## Technical Deep Dive

### Memory layout

```
| Position | PreviousPosition | Velocity | InverseMass | PhysicalMaterialIndex | gap | IsActive | IsPinned |
  12 bytes   12 bytes           12 bytes   4 bytes       2 bytes per element     < 8   1 bit      1 bit
```

Each array takes `Capacity` elements. Arrays with a larger alignment come first, so there are no gaps between them. The
bit arrays follow at the next multiple of 8 bytes, each in whole blocks of 64 bits.

### Sizes

The generator calculates sizes and offsets while compiling, so they are constants. It can't do that for pointers and
system types such as `Guid`: with one of them in the struct, `ElementSize` is a property that uses `sizeof`, and that
array's size per element is rounded up to 8 bytes.

If collections checks are on, every new container compares the calculated sizes with the real ones.

### Limits

A container can hold up to 2,147,483,647 elements (`MaxCapacity`; 63 fewer with flags) and can be larger than 2 GB.

## License

Licensed under the [MIT License](LICENSE).
