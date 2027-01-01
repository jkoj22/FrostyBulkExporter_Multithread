using System.Diagnostics;
using System.Threading;
using Frosty.Core.Windows;

namespace BulkExporterPlugin.Exporters
{
    /// <summary>
    /// Thread safe, throttled progress reporting for the bulk exporter.
    ///
    /// Several worker threads may finish assets at the same time. Updating the
    /// task window (and through it the WPF bindings) for every single one of them
    /// would flood the UI thread, so updates are limited to roughly 25 per second.
    /// </summary>
    internal sealed class ExportProgressReporting
    {
        private readonly FrostyTaskWindow _task;
        private readonly int _total;
        private long _lastTimestamp;

        public ExportProgressReporting(FrostyTaskWindow task, int total)
        {
            _task = task;
            _total = total;
        }

        /// <summary>Reports "completed" out of the total (same semantics as the old export).</summary>
        public void Report(string status, int completed)
        {
            if (_task == null || _total <= 0)
                return;

            long now = Stopwatch.GetTimestamp();
            long last = Interlocked.Read(ref _lastTimestamp);
            if (now - last < Stopwatch.Frequency / 25)
                return;
            if (Interlocked.CompareExchange(ref _lastTimestamp, now, last) != last)
                return;

            try
            {
                _task.Update(status, (completed / (double)_total) * 100.0);
            }
            catch
            {
                // progress reporting must never abort an export
            }
        }
    }
}
