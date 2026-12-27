using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A Cold load reads its ship snapshots with <see cref="ConfigNodeTextReader"/> (todos
    /// REWATCH-RETURN-READS-EVERY-RECORDING and LOAD-SLOW-MANY-SAVES). Every file is still opened,
    /// unpacked and checked against its checksum and its named hash; only the text inside is taken
    /// apart faster, and what that reader refuses goes to stock. Nothing is kept from load to load.
    /// A snapshot read outside a Cold load is read with stock's parser.
    /// </summary>
    internal static class SnapshotQuickRead
    {
        internal static bool IsActive { get; private set; }
        internal static int QuickCount { get; private set; }
        internal static int StockCount { get; private set; }

        /// <summary>Opens the scope for a Cold load.</summary>
        internal static void BeginColdLoad()
        {
            IsActive = true;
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
                "Snapshot texts read in a cold load: quick={0} stock={1}", QuickCount, StockCount));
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
