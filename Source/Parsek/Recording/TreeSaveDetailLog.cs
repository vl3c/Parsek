using System;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>What one recording or branch point writes into the save node, one log line each.</summary>
    internal enum TreeSaveDetail
    {
        Controllers,
        CrewEndStates,
        ResourceManifest,
        InventoryManifest,
        CrewManifest,
        RouteProof,
        BranchPoint,
    }

    /// <summary>
    /// Counts the per-recording detail lines of a save's tree writes, so the save prints one
    /// summary line for all of them: a career of 637 recordings printed about 1,300 (todo
    /// SAVE-FREEZE-MANY-RECORDINGS). Outside a save every line still prints.
    /// </summary>
    internal static class TreeSaveDetailLog
    {
        // Null outside a save's tree writes.
        private static int[] counts;

        internal static void Begin()
        {
            counts = new int[Enum.GetValues(typeof(TreeSaveDetail)).Length];
        }

        /// <summary>True when the line was counted and must not print.</summary>
        internal static bool Counted(TreeSaveDetail detail)
        {
            if (counts == null)
                return false;
            counts[(int)detail]++;
            return true;
        }

        /// <summary>Ends the scope; the summary of what was counted.</summary>
        internal static string End()
        {
            int[] ended = counts;
            counts = null;
            var text = new StringBuilder("OnSave: tree details written:");
            for (int i = 0; ended != null && i < ended.Length; i++)
                text.Append(' ').Append(((TreeSaveDetail)i).ToString()).Append('=')
                    .Append(ended[i].ToString(CultureInfo.InvariantCulture));
            return text.ToString();
        }
    }
}
