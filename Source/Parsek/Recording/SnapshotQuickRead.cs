using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The Cold load that ends a Mission Rewatch reads its ship snapshots with
    /// <see cref="ConfigNodeTextReader"/> (todo REWATCH-RETURN-READS-EVERY-RECORDING). Every file is
    /// still opened, unpacked and checked against its checksum and its named hash as in any Cold
    /// load; only the text inside is taken apart faster, and what that reader refuses goes to stock.
    /// Nothing from before the load is kept, so a file the visit changed or lost, and a save opened
    /// next, are read like any other. Every other load reads with stock's parser.
    /// </summary>
    internal static class SnapshotQuickRead
    {
        internal static bool IsActive { get; private set; }
        internal static int QuickCount { get; private set; }
        internal static int StockCount { get; private set; }

        /// <summary>Opens the scope for a Cold load that is the return of a Mission Rewatch.</summary>
        internal static void BeginColdLoad(bool rewatchReturn)
        {
            IsActive = rewatchReturn;
            QuickCount = 0;
            StockCount = 0;
        }

        /// <summary>Ends the scope and logs what it read. No-op when it never opened.</summary>
        internal static void End()
        {
            if (!IsActive)
                return;
            IsActive = false;
            ParsekLog.Info("RecordingStore", string.Format(CultureInfo.InvariantCulture,
                "Snapshot texts read after the rewatch: quick={0} stock={1}", QuickCount, StockCount));
        }

        /// <summary>The tree of a snapshot's text; false when stock's parser has to read it.</summary>
        internal static bool TryRead(string text, out ConfigNode root)
        {
            root = null;
            if (!IsActive)
                return false;
            if (!ConfigNodeTextReader.TryRead(text, out root))
            {
                StockCount++;
                return false;
            }
            QuickCount++;
            return true;
        }

        internal static void ResetForTesting()
        {
            IsActive = false;
            QuickCount = 0;
            StockCount = 0;
        }
    }
}
