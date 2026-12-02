using System;
using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;

namespace BetterStreams
{
    public sealed class PooledMemoryStream : Stream
    {
        private const int OverexpansionFactor = 2;

        // Same limit as Array.MaxLength (byte arrays) on .NET Core.
        private const int MaxLength = 0x7FFFFFC7;

        private byte[] data;
        private int length;
        private int position;
        private ArrayPool<byte> pool;
        private int isDisposed;

        public PooledMemoryStream()
            : this(ArrayPool<byte>.Shared)
        {
        }

        public PooledMemoryStream(ArrayPool<byte> arrayPool, int capacity = 0)
        {
            this.pool = arrayPool ?? throw new ArgumentNullException(nameof(arrayPool));
            if (capacity > 0)
            {
                this.data = this.pool.Rent(capacity);
            }  
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => true;

        public override long Length { get => this.length; }

        public override long Position
        {
            get => this.position;
            set
            {
                if (value < 0 || value > MaxLength)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                this.position = (int)value;
            }
        }

        public long Capacity => this.data?.Length ?? 0;

        public Span<byte> GetSpan()
        {
            if (this.data != null)
            {
                return this.data.AsSpan(0, this.length);
            }
            else
            {
                return default;
            }
        }

        public Memory<byte> GetMemory()
        {
            if (this.data != null)
            {
                return this.data.AsMemory(0, this.length);
            }
            else
            {
                return default;
            }
        }

        public bool TryGetBuffer(out ArraySegment<byte> buffer)
        {
            if (this.data != null)
            {
                buffer = new ArraySegment<byte>(this.data, 0, this.length);
                return true;
            }

            buffer = default;
            return false;
        }

        public override void Flush()
        {
            this.AssertNotDisposed();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateArgs(buffer, offset, count);
            this.AssertNotDisposed();

            var available = this.length - this.position;
            if (available <= 0 || count == 0)
            {
                return 0;
            }

            var toCopy = Math.Min(count, available);
            Buffer.BlockCopy(this.data, this.position, buffer, offset, toCopy);
            this.position += toCopy;
            return toCopy;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            this.AssertNotDisposed();

            long basePosition;
            switch (origin)
            {
                case SeekOrigin.Begin:
                    basePosition = 0;
                    break;

                case SeekOrigin.Current:
                    basePosition = this.position;
                    break;

                case SeekOrigin.End:
                    basePosition = this.length;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(origin));
            }

            var newPosition = basePosition + offset;
            if (newPosition < 0 || newPosition > MaxLength)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }

            // Like MemoryStream, seeking past the end does not change Length;
            // the gap is zero-filled on the next Write.
            this.position = (int)newPosition;
            return this.position;
        }

        public override void SetLength(long value)
        {
            this.AssertNotDisposed();

            if (value < 0 || value > MaxLength)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            var newLength = (int)value;
            if (newLength > this.Capacity)
            {
                this.SetCapacity(newLength);
            }

            if (newLength > this.length)
            {
                // Rented arrays may contain stale data from other users of the pool.
                Array.Clear(this.data, this.length, newLength - this.length);
            }

            this.length = newLength;
            if (this.position > this.length)
            {
                this.position = this.length;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override void Write(byte[] buffer, int offset, int count)
        {
            ValidateArgs(buffer, offset, count);
            this.AssertNotDisposed();

            if (count == 0)
            {
                return;
            }

            var end = (long)this.position + count;
            if (end > MaxLength)
            {
                throw new IOException("Stream was too long.");
            }

            if (end > this.Capacity)
            {
                var newCapacity = Math.Max(end, Math.Min(end * OverexpansionFactor, MaxLength));
                this.SetCapacity((int)newCapacity);
            }

            if (this.position > this.length)
            {
                // Position was moved past the end: zero the gap instead of exposing stale pooled data.
                Array.Clear(this.data, this.length, this.position - this.length);
            }

            Buffer.BlockCopy(buffer, offset, this.data, this.position, count);

            this.position = (int)end;
            if (this.position > this.length)
            {
                this.length = this.position;
            }
        }

        public void WriteTo(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            AssertNotDisposed();

            if (this.length > 0)
            {
                stream.Write(this.data, 0, this.length);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected override void Dispose(bool disposing)
        {
            if (Interlocked.CompareExchange(ref this.isDisposed, 1, 0) == 0)
            {
                this.position = 0;
                this.length = 0;

                if (this.data != null)
                {
                    this.pool.Return(this.data);
                    this.data = null;
                }
            }

            base.Dispose(disposing);
        }

        private void SetCapacity(int newCapacity)
        {
            var newData = this.pool.Rent(newCapacity);

            if (this.data != null)
            {
                // Copy everything up to Length, not just up to Position:
                // after a seek backwards, bytes beyond Position are still part of the stream.
                Buffer.BlockCopy(this.data, 0, newData, 0, this.length);
                this.pool.Return(data);
            }

            this.data = newData;
        }

        private static void ValidateArgs(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (offset < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }

            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            if (buffer.Length - offset < count)
            {
                throw new ArgumentException("Offset and count exceed the buffer length.");
            }
        }

        private void AssertNotDisposed()
        {
            if (this.isDisposed != 0)
            {
                throw new ObjectDisposedException(nameof(PooledMemoryStream));
            }
        }
    }
}
