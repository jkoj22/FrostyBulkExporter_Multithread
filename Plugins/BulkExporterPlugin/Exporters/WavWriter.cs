using System;
using System.IO;

namespace BulkExporterPlugin.Exporters
{
    /// <summary>
    /// Fast writer for 16 bit PCM WAV files.
    ///
    /// It emits exactly the same RIFF layout that the old
    /// <c>SoundEditorPlugin.WAV</c> based writer produced (RIFF / "fmt " / "data",
    /// no extra chunks, no word alignment padding), so exported audio is byte for
    /// byte identical to what the exporter produced before. The difference is that
    /// no per-frame objects are allocated and the PCM data is copied in large
    /// blocks instead of one <see cref="BinaryWriter.Write(short)"/> call per sample.
    /// </summary>
    internal static class WavWriter
    {
        private const int OutputBufferSize = 1 << 20;   // 1 MiB FileStream buffer
        private const int BlockSamples = 1 << 16;       // samples per BlockCopy (128 KiB of shorts)

        /// <summary>
        /// Writes <paramref name="samples"/> (interleaved, 16 bit signed little endian)
        /// to <paramref name="fileName"/> as a PCM WAV file.
        /// </summary>
        public static void WritePcm16(string fileName, short[] samples, int channelCount, int sampleRate)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            if (samples == null) throw new ArgumentNullException(nameof(samples));
            if (channelCount <= 0) throw new ArgumentOutOfRangeException(nameof(channelCount));
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));

            // The old writer counted whole frames only (frameCount = samples.Length / channelCount).
            int frameCount = samples.Length / channelCount;
            int sampleCount = frameCount * channelCount;
            uint dataBytes = (uint)((long)sampleCount * sizeof(short));

            using (FileStream stream = new FileStream(fileName, FileMode.Create, FileAccess.Write,
                                                      FileShare.None, OutputBufferSize, FileOptions.SequentialScan))
            {
                byte[] header = BuildHeader(dataBytes, (ushort)channelCount, (uint)sampleRate);
                stream.Write(header, 0, header.Length);

                if (sampleCount > 0)
                {
                    byte[] block = new byte[BlockSamples * sizeof(short)];
                    for (int offset = 0; offset < sampleCount; offset += BlockSamples)
                    {
                        int count = Math.Min(BlockSamples, sampleCount - offset);
                        Buffer.BlockCopy(samples, offset * sizeof(short), block, 0, count * sizeof(short));
                        stream.Write(block, 0, count * sizeof(short));
                    }
                }
            }
        }

        private static byte[] BuildHeader(uint dataBytes, ushort channelCount, uint sampleRate)
        {
            byte[] header = new byte[44];

            // "RIFF"
            header[0] = 0x52; header[1] = 0x49; header[2] = 0x46; header[3] = 0x46;
            // RIFF payload size = 4 ("WAVE") + 24 (fmt chunk) + 8 + dataBytes
            WriteUInt32(header, 4, 36u + dataBytes);
            // "WAVE"
            header[8] = 0x57; header[9] = 0x41; header[10] = 0x56; header[11] = 0x45;
            // "fmt "
            header[12] = 0x66; header[13] = 0x6D; header[14] = 0x74; header[15] = 0x20;
            WriteUInt32(header, 16, 16u);                                          // fmt chunk size
            WriteUInt16(header, 20, 1);                                            // WAVE_FORMAT_PCM
            WriteUInt16(header, 22, channelCount);
            WriteUInt32(header, 24, sampleRate);
            WriteUInt32(header, 28, sampleRate * channelCount * 2u);               // average bytes / second
            WriteUInt16(header, 32, (ushort)(channelCount * 2));                    // block align
            WriteUInt16(header, 34, 16);                                           // bits per sample
            // "data"
            header[36] = 0x64; header[37] = 0x61; header[38] = 0x74; header[39] = 0x61;
            WriteUInt32(header, 40, dataBytes);

            return header;
        }

        private static void WriteUInt16(byte[] buffer, int offset, ushort value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
        }

        private static void WriteUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }
    }
}
