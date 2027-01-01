using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Frosty.Core;
using SoundEditorPlugin;

namespace BulkExporterPlugin.Exporters
{
    /// <summary>
    /// Thread-safe front end for the native EALayer3 decoder.
    ///
    /// ealayer3.dll is a libmpg123 based decoder and keeps global decoder state
    /// (for instance mpg123_current_decoder), so a single loaded module instance
    /// must not be called from two threads at the same time.
    ///
    /// To let the bulk exporter run on every core we create one private copy of
    /// the DLL per worker slot: a duplicate DLL loaded from a different file path
    /// gets its own data section and therefore its own copy of the globals. Each
    /// thread grabs a free slot, calls Decode and releases it again.
    ///
    /// If the copies cannot be produced (missing DLL, read only temp directory,
    /// ...) the pool silently falls back to calling the shared module, which is
    /// serialised by an internal lock - slower, but just as safe and correct.
    /// </summary>
    public static class Ealayer3Pool
    {
        private const int LoadWithAlteredSearchPath = 0x00000008;

        private delegate void DecodeNativeFunc(IntPtr buffer, int length, IntPtr callback);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void AudioCallbackNative(IntPtr data, int count, EALayer3.StreamInfo info);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hReservedNull, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetModuleFileName(IntPtr hModule, StringBuilder lpFilename, uint nSize);

        private static readonly object InitLock = new object();
        private static readonly object SlotLock = new object();

        private static readonly AudioCallbackNative CallbackThunk = OnAudioCallback;

        private static bool _initialized;
        private static DecodeNativeFunc[] _decoders;
        private static IntPtr[] _modules;
        private static int[] _freeSlots;
        private static int _freeSlotCount;
        private static IntPtr _callbackPtr;
        private static string[] _tempFiles;

        [ThreadStatic]
        private static Action<short[], int, EALayer3.StreamInfo> _currentSink;

        /// <summary>True when parallel (multi module) decoding is available.</summary>
        public static bool IsParallel => _initialized && _decoders != null;

        /// <summary>Number of parallel decoder slots (1 when the shared module is used).</summary>
        public static int SlotCount => _decoders != null ? _decoders.Length : 1;

        /// <summary>
        /// Drop in replacement for <see cref="EALayer3"/>'s decode entry point that is
        /// safe to call from any number of threads.
        /// </summary>
        public static void Decode(byte[] buffer, int length, Action<short[], int, EALayer3.StreamInfo> sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));

            EnsureInitialized();

            if (_decoders == null)
            {
                // Fallback: shared module, serialised internally.
                EALayer3.Decode(buffer, length, (data, count, info) => sink(data, count, info));
                return;
            }

            int slot = AcquireSlot();
            try
            {
                _currentSink = sink;
                GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try
                {
                    _decoders[slot](handle.AddrOfPinnedObject(), length, _callbackPtr);
                }
                finally
                {
                    handle.Free();
                    _currentSink = null;
                }
            }
            finally
            {
                ReleaseSlot(slot);
            }
        }

        private static void OnAudioCallback(IntPtr data, int count, EALayer3.StreamInfo info)
        {
            Action<short[], int, EALayer3.StreamInfo> sink = _currentSink;
            if (sink == null)
                return;

            // The managed marshaller used to hand the callback a fresh short[] with
            // exactly 'count' elements. Keep that contract.
            short[] samples = new short[count];
            if (count > 0)
                Marshal.Copy(data, samples, 0, count);

            sink(samples, count, info);
        }

        #region -- Pool setup --

        private static void EnsureInitialized()
        {
            if (_initialized)
                return;

            lock (InitLock)
            {
                if (_initialized)
                    return;

                _initialized = true;

                try
                {
                    if (!TryCreatePool())
                    {
                        Log("Audio: using serialised EALayer3 decoding (could not create private DLL copies).", true);
                    }
                }
                catch (Exception e)
                {
                    FreePartialPool();
                    _decoders = null;
                    Log("Audio: using serialised EALayer3 decoding (" + e.Message + ").", true);
                }
            }
        }

        private static bool TryCreatePool()
        {
            string source = FindSourceDll();
            if (source == null)
                return false;

            int slotCount = Math.Max(1, Environment.ProcessorCount);
            string directory = Path.Combine(Path.GetTempPath(), "FrostyBulkExporter");
            Directory.CreateDirectory(directory);

            // Remove leftovers from previous runs (ignore failures).
            try
            {
                foreach (string old in Directory.GetFiles(directory, "ealayer3_*.dll"))
                {
                    try { File.Delete(old); } catch { /* still loaded by another instance */ }
                }
            }
            catch { }

            IntPtr[] modules = new IntPtr[slotCount];
            DecodeNativeFunc[] decoders = new DecodeNativeFunc[slotCount];
            string[] files = new string[slotCount];
            int pid = System.Diagnostics.Process.GetCurrentProcess().Id;

            try
            {
                for (int i = 0; i < slotCount; i++)
                {
                    string target = Path.Combine(directory, "ealayer3_" + pid + "_" + i + ".dll");
                    File.Copy(source, target, true);
                    files[i] = target;

                    IntPtr module = LoadLibraryEx(target, IntPtr.Zero, LoadWithAlteredSearchPath);
                    if (module == IntPtr.Zero)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "LoadLibraryEx failed for " + target);
                    modules[i] = module;

                    IntPtr proc = GetProcAddress(module, "Decode");
                    if (proc == IntPtr.Zero)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "GetProcAddress(Decode) failed");

                    decoders[i] = Marshal.GetDelegateForFunctionPointer<DecodeNativeFunc>(proc);
                }
            }
            catch
            {
                for (int i = 0; i < slotCount; i++)
                {
                    if (modules[i] != IntPtr.Zero)
                        try { FreeLibrary(modules[i]); } catch { }
                    if (files[i] != null)
                        try { File.Delete(files[i]); } catch { }
                }
                return false;
            }

            _modules = modules;
            _decoders = decoders;
            _tempFiles = files;
            _callbackPtr = Marshal.GetFunctionPointerForDelegate(CallbackThunk);

            _freeSlots = new int[slotCount];
            for (int i = 0; i < slotCount; i++)
                _freeSlots[i] = i;
            _freeSlotCount = slotCount;

            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;

            Log("Audio: EALayer3 parallel decoding enabled with " + slotCount + " decoder slots.", false);
            return true;
        }

        private static void FreePartialPool()
        {
            if (_modules != null)
            {
                foreach (IntPtr module in _modules)
                {
                    if (module != IntPtr.Zero)
                        try { FreeLibrary(module); } catch { }
                }
            }

            if (_tempFiles != null)
            {
                foreach (string file in _tempFiles)
                {
                    if (file != null)
                        try { File.Delete(file); } catch { }
                }
            }

            _modules = null;
            _decoders = null;
            _tempFiles = null;
        }

        private static string FindSourceDll()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            string[] candidates =
            {
                Path.Combine(baseDir, "ealayer3.dll"),
                Path.Combine(baseDir, "ThirdParty", "ealayer3.dll"),
                Path.Combine(baseDir, "..", "thirdparty", "ealayer3.dll"),
                Path.Combine(baseDir, "..", "ThirdParty", "ealayer3.dll")
            };

            foreach (string candidate in candidates)
            {
                try
                {
                    if (File.Exists(candidate))
                        return Path.GetFullPath(candidate);
                }
                catch { }
            }

            // Last resort: ask the loader where the already loaded module lives.
            IntPtr handle = GetModuleHandle("ealayer3.dll");
            if (handle != IntPtr.Zero)
            {
                StringBuilder sb = new StringBuilder(1024);
                if (GetModuleFileName(handle, sb, (uint)sb.Capacity) > 0)
                    return sb.ToString();
            }

            return null;
        }

        private static void OnProcessExit(object sender, EventArgs e)
        {
            try { FreePartialPool(); } catch { }
        }

        private static void Log(string message, bool warning)
        {
            try
            {
                if (warning)
                    App.Logger.LogWarning(message);
                else
                    App.Logger.Log(message);
            }
            catch { }
        }

        #endregion

        #region -- Slot management --

        private static int AcquireSlot()
        {
            lock (SlotLock)
            {
                while (_freeSlotCount == 0)
                    System.Threading.Monitor.Wait(SlotLock);

                return _freeSlots[--_freeSlotCount];
            }
        }

        private static void ReleaseSlot(int slot)
        {
            lock (SlotLock)
            {
                _freeSlots[_freeSlotCount++] = slot;
                System.Threading.Monitor.Pulse(SlotLock);
            }
        }

        #endregion
    }
}
