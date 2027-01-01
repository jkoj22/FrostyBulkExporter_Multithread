using System.Collections.Generic;
using System.IO;
using SoundEditorPlugin;
using WAV = SoundEditorPlugin.WAV;

namespace AudioParity
{
    /// <summary>
    /// The WAV writing pipeline exactly as it was implemented before the optimisation
    /// (per-frame WAVDataFrame objects written through BinaryWriter). Produces the
    /// golden bytes that the new streaming writer must match.
    /// </summary>
    internal static class OldWav
    {
        public static byte[] Write(SoundDataTrack track)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(ms))
            {
                WAV.WAVFormatChunk fmt = new WAV.WAVFormatChunk(
                    WAV.WAVFormatChunk.DataFormats.WAVE_FORMAT_PCM,
                    (ushort)track.ChannelCount,
                    (uint)track.SampleRate,
                    (uint)(track.ChannelCount * 2 * track.SampleRate),
                    (ushort)(2 * track.ChannelCount),
                    16);

                List<WAV.WAVDataFrame> frames = new List<WAV.WAVDataFrame>();
                for (int i = 0; i < track.Samples.Length / track.ChannelCount; i++)
                {
                    WAV.WAV16BitDataFrame frame = new WAV.WAV16BitDataFrame((ushort)track.ChannelCount);
                    for (int channel = 0; channel < track.ChannelCount; channel++)
                    {
                        frame.Data[channel] = track.Samples[i * track.ChannelCount + channel];
                    }
                    frames.Add(frame);
                }

                WAV.WAVDataChunk data = new WAV.WAVDataChunk(fmt, frames);
                WAV.RIFFMainChunk main = new WAV.RIFFMainChunk(
                    new WAV.RIFFChunkHeader(0, new byte[] { 0x52, 0x49, 0x46, 0x46 }, 0),
                    new byte[] { 0x57, 0x41, 0x56, 0x45 });

                main.Write(writer, new List<WAV.IRIFFChunk>(new WAV.IRIFFChunk[] { fmt, data }));
                writer.Flush();
                return ms.ToArray();
            }
        }
    }
}
