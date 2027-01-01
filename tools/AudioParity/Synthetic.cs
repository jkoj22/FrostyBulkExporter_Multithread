using System;
using System.IO;

namespace AudioParity
{
    /// <summary>Builds small synthetic Frostbite sound buffers for the parity tests.</summary>
    internal static class Synthetic
    {
        private static void WriteUInt16BE(BinaryWriter bw, ushort value)
        {
            bw.Write((byte)(value >> 8));
            bw.Write((byte)value);
        }

        private static void WriteUInt32BE(BinaryWriter bw, uint value)
        {
            bw.Write((byte)(value >> 24));
            bw.Write((byte)(value >> 16));
            bw.Write((byte)(value >> 8));
            bw.Write((byte)value);
        }

        private static void WriteHeader(BinaryWriter bw, byte codec, int channels, int sampleRate, int totalSamples)
        {
            WriteUInt32BE(bw, 0x4800000Cu);
            bw.Write(codec);
            bw.Write((byte)((channels - 1) << 2));
            WriteUInt16BE(bw, (ushort)sampleRate);
            WriteUInt32BE(bw, (uint)(0x40000000 | (totalSamples & 0x00ffffff)));
        }

        /// <summary>Mirrors the layout produced by FrostySoundDataEditor.CreatePcm16BigSound.</summary>
        public static byte[] Pcm16bPayload(int channels, int sampleRate, int frameCount, Random rnd)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                WriteHeader(bw, 0x12, channels, sampleRate, frameCount);

                int written = 0;
                while (written < frameCount)
                {
                    int n = Math.Min(0x2600, frameCount - written);

                    WriteUInt32BE(bw, (uint)((n * channels * 2 + 8) | 0x44000000));
                    WriteUInt32BE(bw, (uint)n);

                    for (int i = 0; i < n * channels; i++)
                        WriteUInt16BE(bw, (ushort)(short)rnd.Next(short.MinValue, short.MaxValue + 1));

                    written += n;
                }

                WriteUInt32BE(bw, 0x45000004);  // end of stream marker
                return ms.ToArray();
            }
        }

        /// <summary>Builds a XAS (EA ADPCM) style buffer: header, N blocks of 76 bytes/channel, terminator.</summary>
        public static byte[] XasPayload(int channels, int sampleRate, int blockGroups, Random rnd)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                WriteHeader(bw, 0x14, channels, sampleRate, 128 * channels * blockGroups);

                for (int g = 0; g < blockGroups; g++)
                {
                    // ReadUShort() (little endian) sees 0x44 -> not a terminator.
                    bw.Write((byte)0x44);
                    bw.Write((byte)0x00);

                    WriteUInt16BE(bw, (ushort)(76 * channels));   // block size
                    WriteUInt32BE(bw, (uint)(128 * channels));    // samples

                    for (int j = 0; j < channels; j++)
                    {
                        byte[] block = new byte[76];
                        rnd.NextBytes(block);

                        // XAS.Decode uses ((byte)&0x0F) as an index into a 4 entry const
                        // table (consts1/consts2), so real streams only use values 0..3.
                        for (int k = 0; k < 4; k++)
                            block[k * 4] &= 0xF3;

                        bw.Write(block);
                    }
                }

                // terminator: ReadUShort() little endian sees 0x45
                bw.Write((byte)0x45);
                bw.Write((byte)0x00);
                bw.Write((byte)0x00);
                bw.Write((byte)0x00);

                return ms.ToArray();
            }
        }

        public static byte[] RandomBytes(int count, int seed)
        {
            byte[] data = new byte[count];
            new Random(seed).NextBytes(data);
            return data;
        }
    }
}
