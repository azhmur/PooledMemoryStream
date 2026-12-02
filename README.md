# PooledMemoryStream

[![Build](https://github.com/azhmur/PooledMemoryStream/actions/workflows/dotnetcore.yml/badge.svg)](https://github.com/azhmur/PooledMemoryStream/actions/workflows/dotnetcore.yml)
[![NuGet](https://img.shields.io/nuget/v/PooledMemoryStream.svg)](https://www.nuget.org/packages/PooledMemoryStream)

A `MemoryStream` replacement that rents its buffer from an `ArrayPool<byte>` instead of allocating new arrays.
When it is disposed, the buffer goes back to the pool, so creating streams over and over produces almost no garbage.
It helps most when streams are large enough to reach the Large Object Heap.

- One contiguous buffer: `GetSpan()`, `GetMemory()` and `TryGetBuffer()` give direct access without copying.
- Targets `netstandard2.0`, so it runs on .NET Framework 4.6.1+, .NET Core and .NET 5–11.
- A single small class with no dependencies except `System.Memory` and `System.Buffers`.

## Install

```powershell
dotnet add package PooledMemoryStream
```

## Usage

```csharp
using BetterStreams;

using (var stream = new PooledMemoryStream())
{
    serializer.Serialize(stream, value);

    // Use the written bytes directly, without copying...
    ReadOnlySpan<byte> bytes = stream.GetSpan();

    // ...or rewind and read it like any other stream.
    stream.Position = 0;
    await stream.CopyToAsync(destination);
} // the buffer goes back to the pool here
```

To use a custom pool, or to rent an initial buffer up front:

```csharp
var pool = ArrayPool<byte>.Create(maxArrayLength: 16 * 1024 * 1024, maxArraysPerBucket: 16);
using var stream = new PooledMemoryStream(pool, capacity: 64 * 1024);
```

## API

Beyond the standard `Stream` members (`Read`, `Write`, `Seek`, `SetLength`, `Position`, `Length`, ...):

| Member | Description |
|---|---|
| `PooledMemoryStream()` | Uses `ArrayPool<byte>.Shared`. |
| `PooledMemoryStream(ArrayPool<byte> pool, int capacity = 0)` | Uses the given pool, optionally renting `capacity` bytes up front. |
| `Capacity` | Size of the currently rented buffer (0 before the first write). |
| `GetSpan()` / `GetMemory()` | The written data (`0..Length`) as a `Span<byte>` / `Memory<byte>`. |
| `TryGetBuffer(out ArraySegment<byte>)` | The written data as an `ArraySegment<byte>`; returns `false` if nothing has been rented yet. |
| `WriteTo(Stream)` | Writes the whole contents to another stream, whatever the current `Position`. |

## Behaviour

- **Works like `MemoryStream`.** Seeking past the end does not change `Length`. A later `Write` fills the gap with zeros, and so does a `SetLength` that grows the stream. Pooled arrays can hold stale data, but it is never exposed.
- **Growth.** When a write doesn't fit, the stream rents a buffer twice the required size, copies the existing data and returns the old buffer. The size is capped at the maximum array length, about 2 GB. Writing beyond that throws `IOException`.
- **Disposal returns the buffer.** Don't keep a `Span`, `Memory` or `ArraySegment` from the stream after disposing it, because the pool may already have handed that array to someone else. Copy the data first if you need it longer.
- **Not thread-safe**, like `MemoryStream`.

## Benchmarks

Each operation creates a stream, writes `Length` bytes to it in 4 KB blocks, and disposes it.
[Benchmarks/Streams.cs](https://github.com/azhmur/PooledMemoryStream/blob/master/Benchmarks/Streams.cs) compares this library with:

- `MemoryStream`, which is built in.
- [Microsoft.IO.RecyclableMemoryStream](https://www.nuget.org/packages/Microsoft.IO.RecyclableMemoryStream) 4.0.1.
- [PooledStream](https://www.nuget.org/packages/PooledStream) 0.3.0, shown as `PoolStream`.
- [SmallBlockMemoryStream](https://www.nuget.org/packages/SmallBlockMemoryStream) 1.0.0.

```
BenchmarkDotNet v0.16.0-preview.2, Windows 11 (10.0.26300.9974)
12th Gen Intel Core i7-12700K 3.61GHz, 1 CPU, 20 logical and 12 physical cores
.NET SDK 11.0.100
  [Host]    : .NET 11.0.0 (11.0.0, 11.0.26.53018), X64 RyuJIT x86-64-v3
  MediumRun : .NET 11.0.0 (11.0.0, 11.0.26.53018), X64 RyuJIT x86-64-v3

Job=MediumRun  Server=True  IterationCount=15  LaunchCount=1  WarmupCount=10
```

| Method                 | Length |         Mean |         Error |        StdDev |   Gen0 |   Gen1 |   Gen2 | Allocated |
|----------------------- |-------:|-------------:|--------------:|--------------:|-------:|-------:|-------:|----------:|
| PoolStream             |     24 |     15.88 ns |      0.384 ns |      0.341 ns | 0.0019 |      - |      - |      56 B |
| **PooledMemoryStream** |     24 |     18.29 ns |      0.361 ns |      0.320 ns | 0.0012 |      - |      - |      56 B |
| MemoryStream           |     24 |     36.31 ns |      0.386 ns |      0.323 ns | 0.0073 |      - |      - |     344 B |
| SmallBlockMemoryStream |     24 |     48.59 ns |      0.613 ns |      0.574 ns | 0.0098 |      - |      - |     464 B |
| RecyclableMemoryStream |     24 |    169.83 ns |      2.071 ns |      1.836 ns | 0.0057 |      - |      - |     280 B |
| **PooledMemoryStream** | 10,000 |    129.44 ns |      0.824 ns |      0.771 ns | 0.0012 |      - |      - |      56 B |
| PoolStream             | 10,000 |    185.60 ns |     19.865 ns |     17.610 ns | 0.0014 | 0.0001 | 0.0001 |      56 B |
| RecyclableMemoryStream | 10,000 |    387.77 ns |     12.601 ns |     11.787 ns | 0.0057 |      - |      - |     280 B |
| SmallBlockMemoryStream | 10,000 |  1,547.56 ns |     67.513 ns |     59.849 ns | 0.3605 | 0.0057 |      - |   16640 B |
| MemoryStream           | 10,000 |  2,570.71 ns |     45.987 ns |     43.016 ns | 0.6256 | 0.0153 |      - |   28808 B |
| RecyclableMemoryStream | 100,000|  1,733.67 ns |      5.311 ns |      4.435 ns | 0.0057 |      - |      - |     280 B |
| **PooledMemoryStream** | 100,000|  2,194.86 ns |     10.501 ns |      9.823 ns |      - |      - |      - |      56 B |
| PoolStream             | 100,000|  2,845.93 ns |     23.600 ns |     20.921 ns |      - |      - |      - |      56 B |
| SmallBlockMemoryStream | 100,000| 11,764.70 ns |    270.188 ns |    239.515 ns | 3.0060 | 0.4272 |      - |  131400 B |
| MemoryStream           | 100,000| 98,932.09 ns | 18,790.190 ns | 17,576.356 ns | 5.8594 | 3.2959 | 3.2959 |  258266 B |

What the results show:

- **Small streams (24 B):** about 2× faster than `MemoryStream`, and it allocates only the 56-byte stream object.
- **Medium streams (10 KB):** the fastest of all five, about 20× faster than `MemoryStream`.
- **Large streams (100 KB):** about 45× faster than `MemoryStream`, with no Gen2 collections. `RecyclableMemoryStream` is about 20% faster here because it chains fixed-size blocks instead of copying on growth. The price is no single contiguous buffer and slow setup for small streams.

To run the benchmarks yourself:

```powershell
dotnet run -c Release --project Benchmarks -- --filter '*'
```

## Releasing

Pushing a `v*` tag (for example `v1.1.0`) triggers [publish.yml](https://github.com/azhmur/PooledMemoryStream/blob/master/.github/workflows/publish.yml), which:

1. Runs the tests.
2. Packs the library, with the version taken from the tag.
3. Publishes it to NuGet using [trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so there's no stored API key.

## License

MIT
