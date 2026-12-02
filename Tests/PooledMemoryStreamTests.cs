// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Xunit;
using System.Collections.Generic;
using BetterStreams;
using System.IO;
using System;

namespace BetterStream.Tests
{
    public partial class PooledMemoryStreamTests
    {

        [Fact]
        public static void MemoryStream_WriteByte_BeyondCapacity()
        {
            using (PooledMemoryStream memoryStream = new PooledMemoryStream())
            {
                long origLength = memoryStream.Length;
                byte[] bytes = new byte[10];
                for (int i = 0; i < bytes.Length; i++)
                    bytes[i] = (byte)i;
                int spanPastEnd = 5;
                memoryStream.Seek(spanPastEnd, SeekOrigin.End);

                // Test WriteByte
                origLength = memoryStream.Length;
                memoryStream.Position = memoryStream.Length + spanPastEnd;
                memoryStream.WriteByte(0x42);
                long expected = origLength + spanPastEnd + 1;
                Assert.Equal(expected, memoryStream.Position);
                Assert.Equal(expected, memoryStream.Length);
            }
        }

        [Fact]
        public static void MemoryStream_LengthTest()
        {
            using (PooledMemoryStream ms2 = new PooledMemoryStream())
            {
                // [] Get the Length when position is at length
                ms2.SetLength(50);
                ms2.Position = 50;
                StreamWriter sw2 = new StreamWriter(ms2);
                for (char c = 'a'; c < 'f'; c++)
                    sw2.Write(c);
                sw2.Flush();
                Assert.Equal(55, ms2.Length);

                // Somewhere in the middle (set the length to be shorter.)
                ms2.SetLength(30);
                Assert.Equal(30, ms2.Length);
                Assert.Equal(30, ms2.Position);

                // Increase the length
                ms2.SetLength(100);
                Assert.Equal(100, ms2.Length);
                Assert.Equal(30, ms2.Position);
            }
        }

        [Fact]
        public static void MemoryStream_LengthTest_Negative()
        {
            using (PooledMemoryStream ms2 = new PooledMemoryStream())
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => ms2.SetLength(long.MaxValue));
                Assert.Throws<ArgumentOutOfRangeException>(() => ms2.SetLength(-2));
            }
        }

        [Fact]
        public static void MemoryStream_WriteToTests()
        {
            using (PooledMemoryStream ms2 = new PooledMemoryStream())
            {
                byte[] bytArrRet;
                byte[] bytArr = new byte[] { byte.MinValue, byte.MaxValue, 1, 2, 3, 4, 5, 6, 128, 250 };

                // [] Write to FileStream, check the filestream
                ms2.Write(bytArr, 0, bytArr.Length);

                using (PooledMemoryStream readonlyStream = new PooledMemoryStream())
                {
                    ms2.WriteTo(readonlyStream);
                    readonlyStream.Flush();
                    readonlyStream.Position = 0;
                    bytArrRet = new byte[(int)readonlyStream.Length];
                    readonlyStream.ReadExactly(bytArrRet, 0, (int)readonlyStream.Length);
                    for (int i = 0; i < bytArr.Length; i++)
                    {
                        Assert.Equal(bytArr[i], bytArrRet[i]);
                    }
                }
            }

            // [] Write to memoryStream, check the memoryStream
            using (PooledMemoryStream ms2 = new PooledMemoryStream())
            using (PooledMemoryStream ms3 = new PooledMemoryStream())
            {
                byte[] bytArrRet;
                byte[] bytArr = new byte[] { byte.MinValue, byte.MaxValue, 1, 2, 3, 4, 5, 6, 128, 250 };

                ms2.Write(bytArr, 0, bytArr.Length);
                ms2.WriteTo(ms3);
                ms3.Position = 0;
                bytArrRet = new byte[(int)ms3.Length];
                ms3.ReadExactly(bytArrRet, 0, (int)ms3.Length);
                for (int i = 0; i < bytArr.Length; i++)
                {
                    Assert.Equal(bytArr[i], bytArrRet[i]);
                }
            }
        }

        [Fact]
        public static void MemoryStream_CopyTo_Invalid()
        {
            PooledMemoryStream memoryStream;
            using (memoryStream = new PooledMemoryStream())
            {
                AssertExtensions.Throws<ArgumentNullException>("destination", () => memoryStream.CopyTo(destination: null));

                // Validate the destination parameter first.
                AssertExtensions.Throws<ArgumentNullException>("destination", () => memoryStream.CopyTo(destination: null, bufferSize: 0));
                AssertExtensions.Throws<ArgumentNullException>("destination", () => memoryStream.CopyTo(destination: null, bufferSize: -1));

                // Then bufferSize.
                AssertExtensions.Throws<ArgumentOutOfRangeException>("bufferSize", () => memoryStream.CopyTo(Stream.Null, bufferSize: 0)); // 0-length buffer doesn't make sense.
                AssertExtensions.Throws<ArgumentOutOfRangeException>("bufferSize", () => memoryStream.CopyTo(Stream.Null, bufferSize: -1));
            }

            // After the Stream is disposed, we should fail on all CopyTos.
            AssertExtensions.Throws<ArgumentOutOfRangeException>("bufferSize", () => memoryStream.CopyTo(Stream.Null, bufferSize: 0)); // Not before bufferSize is validated.
            AssertExtensions.Throws<ArgumentOutOfRangeException>("bufferSize", () => memoryStream.CopyTo(Stream.Null, bufferSize: -1));

            PooledMemoryStream disposedStream = memoryStream;

            // We should throw first for the source being disposed...
            Assert.Throws<ObjectDisposedException>(() => memoryStream.CopyTo(disposedStream, 1));

        }

        [Fact]
        public static void Grow_AfterSeekBack_PreservesDataBeyondPosition()
        {
            using (var stream = new PooledMemoryStream(System.Buffers.ArrayPool<byte>.Create(), capacity: 16))
            {
                var first = new byte[16];
                for (int i = 0; i < first.Length; i++)
                    first[i] = (byte)(i + 1);
                stream.Write(first, 0, first.Length);

                // Seek back, then grow via SetLength to force a reallocation.
                stream.Position = 4;
                stream.SetLength(80);

                Assert.Equal(4, stream.Position);
                stream.Position = 0;
                var result = new byte[stream.Length];
                Assert.Equal(result.Length, stream.Read(result, 0, result.Length));

                Assert.Equal(first, result.AsSpan(0, 16).ToArray());
                Assert.Equal(new byte[64], result.AsSpan(16).ToArray());
            }
        }

        [Fact]
        public static void Seek_PastEnd_DoesNotChangeLength()
        {
            using (var stream = new PooledMemoryStream())
            {
                stream.Write(new byte[] { 1, 2, 3 }, 0, 3);

                Assert.Equal(10, stream.Seek(10, SeekOrigin.Begin));
                Assert.Equal(3, stream.Length);

                Assert.Equal(13, stream.Seek(10, SeekOrigin.End));
                Assert.Equal(3, stream.Length);

                Assert.Equal(1000, stream.Seek(987, SeekOrigin.Current));
                Assert.Equal(3, stream.Length);

                Assert.Throws<ArgumentOutOfRangeException>(() => stream.Seek(-1, SeekOrigin.Begin));
                Assert.Throws<ArgumentOutOfRangeException>(() => stream.Position = -1);
                Assert.Throws<ArgumentOutOfRangeException>(() => stream.Position = long.MaxValue);
            }
        }

        [Fact]
        public static void WriteAfterSeekPastEnd_ZeroFillsGap()
        {
            // Dirty a private pool so the next rent returns stale data.
            var pool = System.Buffers.ArrayPool<byte>.Create();
            var dirty = pool.Rent(16); // same bucket the stream rents on first write
            dirty.AsSpan().Fill(0xFF);
            pool.Return(dirty);

            using (var stream = new PooledMemoryStream(pool))
            {
                stream.Write(new byte[] { 1 }, 0, 1);
                stream.Seek(5, SeekOrigin.Current);
                stream.Write(new byte[] { 2 }, 0, 1);

                Assert.Equal(7, stream.Length);
                Assert.True(stream.TryGetBuffer(out var buffer));
                Assert.Equal(new byte[] { 1, 0, 0, 0, 0, 0, 2 }, buffer.ToArray());
            }
        }

        [Fact]
        public static void SetLength_Grow_ZeroFills()
        {
            var pool = System.Buffers.ArrayPool<byte>.Create();
            var dirty = pool.Rent(64);
            dirty.AsSpan().Fill(0xFF);
            pool.Return(dirty);

            using (var stream = new PooledMemoryStream(pool, capacity: 64))
            {
                stream.Write(new byte[] { 1, 2 }, 0, 2);
                stream.SetLength(1);
                stream.SetLength(5);

                Assert.True(stream.TryGetBuffer(out var buffer));
                Assert.Equal(new byte[] { 1, 0, 0, 0, 0 }, buffer.ToArray());
            }
        }

        [Fact]
        public static void Read_AtOrPastEnd_ReturnsZero()
        {
            using (var stream = new PooledMemoryStream())
            {
                var buffer = new byte[10];

                // Fresh stream with no buffer allocated.
                Assert.Equal(0, stream.Read(buffer, 0, buffer.Length));

                stream.Write(new byte[] { 1, 2, 3 }, 0, 3);
                Assert.Equal(0, stream.Read(buffer, 0, buffer.Length));

                stream.Position = 100;
                Assert.Equal(0, stream.Read(buffer, 0, buffer.Length));
                Assert.Equal(100, stream.Position);
            }
        }

        [Fact]
        public static void WriteTo_EmptyStream_DoesNotThrow()
        {
            using (var stream = new PooledMemoryStream())
            using (var target = new MemoryStream())
            {
                stream.WriteTo(target);
                Assert.Equal(0, target.Length);
            }
        }

        [Fact]
        public static void Write_InvalidArguments_Throws()
        {
            using (var stream = new PooledMemoryStream())
            {
                Assert.Throws<ArgumentNullException>(() => stream.Write(null, 0, 0));
                Assert.Throws<ArgumentOutOfRangeException>(() => stream.Write(new byte[1], -1, 0));
                Assert.Throws<ArgumentOutOfRangeException>(() => stream.Write(new byte[1], 0, -1));
                Assert.Throws<ArgumentException>(() => stream.Write(new byte[1], 1, 1));
                Assert.Throws<ArgumentException>(() => stream.Read(new byte[1], 1, 1));
            }
        }

        [Fact]
        public static void Write_BeyondMaxLength_ThrowsIOException()
        {
            using (var stream = new PooledMemoryStream())
            {
                stream.Position = 0x7FFFFFC7;
                Assert.Throws<IOException>(() => stream.Write(new byte[1], 0, 1));
            }
        }
    }
}