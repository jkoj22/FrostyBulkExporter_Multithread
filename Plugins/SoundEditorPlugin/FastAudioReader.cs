using System;
using FrostySdk.IO;

namespace SoundEditorPlugin
{
    /// <summary>
    /// Byte-array equivalent of <see cref="NativeReader"/> for the audio decoders.
    ///
    /// It reproduces NativeReader's exact stream semantics, including the fact that
    /// <c>FillBuffer</c> ignores the return value of <c>Stream.Read</c>: at the end of
    /// the buffer the 20 byte scratch buffer keeps its previous content. Decoding the
    /// same input therefore yields bit identical samples, just far faster: no
    /// MemoryStream, no virtual call per sample.
    /// </summary>
    internal sealed class FastAudioReader
    {
        private readonly byte[] src;
        private readonly byte[] scratch = new byte[20];
        private int pos;

        public FastAudioReader(byte[] source)
        {
            src = source ?? throw new ArgumentNullException(nameof(source));
        }

        public int Position { get => pos; set => pos = value; }
        public int Length => src.Length;

        /// <summary>Mirror of NativeReader.FillBuffer (short reads leave stale bytes).</summary>
        private void Fill(int numBytes)
        {
            int available = src.Length - pos;
            int count = available < numBytes ? (available > 0 ? available : 0) : numBytes;

            if (count > 0)
            {
                Buffer.BlockCopy(src, pos, scratch, 0, count);
                pos += count;
            }
        }

        public byte ReadByte() { Fill(1); return scratch[0]; }

        public ushort ReadUShort() => ReadUShort(Endian.Little);

        public ushort ReadUShort(Endian inEndian)
        {
            Fill(2);
            if (inEndian == Endian.Little)
                return (ushort)(scratch[0] | (scratch[1] << 8));
            return (ushort)(scratch[1] | (scratch[0] << 8));
        }

        public short ReadShort(Endian inEndian)
        {
            Fill(2);
            if (inEndian == Endian.Little)
                return (short)(scratch[0] | (scratch[1] << 8));
            return (short)(scratch[1] | (scratch[0] << 8));
        }

        public int ReadInt(Endian inEndian) => (int)ReadUInt(inEndian);

        public uint ReadUInt(Endian inEndian)
        {
            Fill(4);
            if (inEndian == Endian.Little)
                return (uint)(scratch[0] | scratch[1] << 8 | scratch[2] << 16 | scratch[3] << 24);
            return (uint)(scratch[3] | scratch[2] << 8 | scratch[1] << 16 | scratch[0] << 24);
        }

        /// <summary>Mirror of NativeReader.ReadBytes: reads as much as is available, zero pads the rest.</summary>
        public byte[] ReadBytes(int count)
        {
            byte[] outBuffer = new byte[count];

            int available = src.Length - pos;
            int toCopy = available < count ? (available > 0 ? available : 0) : count;

            if (toCopy > 0)
            {
                Buffer.BlockCopy(src, pos, outBuffer, 0, toCopy);
                pos += toCopy;
            }

            return outBuffer;
        }
    }

    /// <summary>
    /// Minimal growable <c>short[]</c> used by the audio decoders. Replaces the
    /// per channel <c>List&lt;short&gt;</c> instances of the original implementation
    /// (same amortised growth, no boxing, no interface enumerator).
    /// </summary>
    internal sealed class ShortAccumulator
    {
        private short[] data;
        private int count;

        public ShortAccumulator(int initialCapacity = 1024)
        {
            data = new short[initialCapacity < 4 ? 4 : initialCapacity];
        }

        public int Count => count;

        public short this[int index] => data[index];

        public void Add(short value)
        {
            if (count == data.Length)
                Array.Resize(ref data, data.Length * 2);
            data[count++] = value;
        }

        public void AddRange(short[] values)
        {
            int needed = count + values.Length;
            if (needed > data.Length)
            {
                int newSize = data.Length;
                while (newSize < needed) newSize *= 2;
                Array.Resize(ref data, newSize);
            }

            Buffer.BlockCopy(values, 0, data, count * sizeof(short), values.Length * sizeof(short));
            count = needed;
        }

        public short[] ToArray()
        {
            short[] result = new short[count];
            Buffer.BlockCopy(data, 0, result, 0, count * sizeof(short));
            return result;
        }
    }
}
