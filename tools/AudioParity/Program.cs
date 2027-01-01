using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using BulkExporterPlugin.Exporters;
using SoundEditorPlugin;

namespace AudioParity
{
    /// <summary>
    /// Verifies that the optimised audio export produces exactly the same output as the
    /// old implementation. Usage: AudioParity.exe [output dir] (default: %TEMP%\AudioParity).
    /// </summary>
    internal static class Program
    {
        private static int _failures;
        private static int _checks;

        private static int Main(string[] args)
        {
            string outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "AudioParity");
            Directory.CreateDirectory(outDir);

            TestPcm16b();
            TestXas();
            TestWav(outDir);
            TestEalayer3Pool();

            Console.WriteLine();
            Console.WriteLine("Checks run: " + _checks + ", failures: " + _failures);
            Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : "SOME CHECKS FAILED");
            return _failures == 0 ? 0 : 1;
        }

        private static void TestPcm16b()
        {
            int[] channelCounts = { 1, 2, 4, 6, 8 };
            int[] frameCounts = { 0, 1, 7, 63, 4096, 50000 };

            foreach (int ch in channelCounts)
            {
                foreach (int fc in frameCounts)
                {
                    byte[] payload = Synthetic.Pcm16bPayload(ch, 48000, fc, new Random(1000 + ch * 37 + fc));
                    short[] reference = OldDecoders.Pcm16bDecode(payload);
                    short[] actual = Pcm16b.Decode(payload);
                    Check("Pcm16b ch=" + ch + " frames=" + fc, Same(reference, actual));
                }
            }
        }

        private static void TestXas()
        {
            int[] channelCounts = { 1, 2, 4 };
            int[] blockGroups = { 0, 1, 3 };

            foreach (int ch in channelCounts)
            {
                foreach (int bg in blockGroups)
                {
                    byte[] payload = Synthetic.XasPayload(ch, 48000, bg, new Random(2000 + ch * 71 + bg));
                    short[] reference = OldDecoders.XasDecode(payload);
                    short[] actual = XAS.Decode(payload);
                    Check("XAS ch=" + ch + " blocks=" + bg, Same(reference, actual));
                }
            }
        }

        private static void TestWav(string outDir)
        {
            int[] channelCounts = { 1, 2, 4, 6 };
            int[] frameCounts = { 0, 1, 3, 1023, 100000 };
            int[] sampleRates = { 22050, 44100, 48000 };

            int idx = 0;
            foreach (int ch in channelCounts)
            {
                foreach (int fc in frameCounts)
                {
                    int sr = sampleRates[idx % sampleRates.Length];
                    idx++;

                    Random rnd = new Random(3000 + ch * 91 + fc);
                    short[] samples = new short[fc * ch];
                    for (int i = 0; i < samples.Length; i++)
                        samples[i] = (short)rnd.Next(short.MinValue, short.MaxValue + 1);

                    SoundDataTrack track = new SoundDataTrack { ChannelCount = ch, SampleRate = sr, Samples = samples };

                    byte[] reference = OldWav.Write(track);
                    string file = Path.Combine(outDir, "parity_" + ch + "_" + fc + ".wav");
                    new AudioExporter().Export(track, file);
                    byte[] actual = File.ReadAllBytes(file);

                    Check("Wav ch=" + ch + " frames=" + fc + " rate=" + sr, Same(reference, actual));
                }
            }
        }

        private static void TestEalayer3Pool()
        {
            byte[] garbage = Synthetic.RandomBytes(4096, 42);

            bool directThrows = false;
            try
            {
                EALayer3.Decode(garbage, garbage.Length, (short[] d, int c, EALayer3.StreamInfo i) => { });
            }
            catch (Exception)
            {
                directThrows = true;
            }

            bool poolThrows = false;
            try
            {
                Ealayer3Pool.Decode(garbage, garbage.Length, (data, count, info) => { });
            }
            catch (Exception)
            {
                poolThrows = true;
            }

            Check("EALayer3 pool behaves like the direct call on garbage input", directThrows == poolThrows);
            Check("EALayer3 pool uses private DLL copies (IsParallel)", Ealayer3Pool.IsParallel);
            Console.WriteLine("  Ealayer3Pool.IsParallel=" + Ealayer3Pool.IsParallel + " slots=" + Ealayer3Pool.SlotCount);

            // The native decoder rejects the garbage buffer (SEHException). Hammer it from 8
            // threads at once to confirm the slot management does not deadlock.
            List<Thread> threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                Thread th = new Thread(() =>
                {
                    for (int i = 0; i < 50; i++)
                    {
                        try
                        {
                            Ealayer3Pool.Decode(garbage, garbage.Length, (data, count, info) => { });
                        }
                        catch (Exception)
                        {
                            // expected - the native decoder rejects garbage
                        }
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads) th.Join();

            Check("EALayer3 parallel decode (8 threads x 50) completes without deadlock", true);
        }

        private static bool Same(short[] a, short[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static void Check(string name, bool ok)
        {
            _checks++;
            if (!ok) _failures++;
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name);
        }
    }
}
