using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// How often the garbage collector ran since the last reading, and how full the managed heap
    /// is. KSP's mono stops the game for a whole collection, so collections per minute is the
    /// number of such pauses a player meets. Read by the <c>OnSave</c> diagnostics line, whose
    /// first reading after a flight covers that flight.
    /// </summary>
    internal sealed class GcRateMeter
    {
        private bool started;
        private double lastSeconds;
        private int lastCollections;

        /// <summary>
        /// The text for a reading at <paramref name="seconds"/> of real time, with the window
        /// since the previous reading; starts the next window.
        /// </summary>
        internal string Read(double seconds, int collections, long heapBytes)
        {
            string heap = (heapBytes / (1024.0 * 1024.0)).ToString("F0", CultureInfo.InvariantCulture);
            string text;
            if (started && seconds > lastSeconds)
            {
                int ran = collections - lastCollections;
                double window = seconds - lastSeconds;
                text = string.Format(CultureInfo.InvariantCulture,
                    "gc={0} in {1:F1}s ({2:F1}/min) managedHeap={3}MB", ran, window, ran * 60.0 / window, heap);
            }
            else
            {
                text = "gc=first-reading managedHeap=" + heap + "MB";
            }
            started = true;
            lastSeconds = seconds;
            lastCollections = collections;
            return text;
        }

        internal void Reset()
        {
            started = false;
            lastSeconds = 0.0;
            lastCollections = 0;
        }
    }
}
