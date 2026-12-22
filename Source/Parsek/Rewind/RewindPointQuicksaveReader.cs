using System;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// Reads a Re-Fly point's stored quicksave (<c>&lt;rpId&gt;.sfs.gz</c> or
    /// <c>&lt;rpId&gt;.sfs</c>, resolved by <c>RewindInvoker.ResolveStoredQuicksavePath</c>)
    /// into a <c>ConfigNode</c>. A type of its own, apart from <c>RewindInvoker</c>, so the
    /// gate's nested part-loader check reads it without a call back into its outer type,
    /// which would add that pair to the architecture cut residue.
    /// </summary>
    internal static class RewindPointQuicksaveReader
    {
        /// <summary>
        /// Test seam: when non-null, called instead of <c>File.WriteAllBytes</c> to write the
        /// expanded copy (path, plain bytes), so a test can see the temp path or make the write
        /// fail as a full or read-only temp folder would.
        /// </summary>
        internal static Action<string, byte[]> WriteExpandedCopyForTesting;

        /// <summary>
        /// Loads a stored point quicksave as <c>ConfigNode.Load</c> loads a plain one. A plain
        /// file is loaded in place; a compressed one is verified in memory (throws
        /// <see cref="RewindFileDamagedException"/> on damage), its plain bytes written to a
        /// private file under the system temp folder (never the save folder, so neither the
        /// Load menu nor the file collector sees it), loaded with the same
        /// <c>ConfigNode.Load</c> and deleted. <c>ConfigNode.Parse</c> is not used: decompiled,
        /// it splits on <c>\n</c> and <c>\r</c> instead of reading lines and returns a node
        /// where <c>Load</c> returns null (design 13, P6). An <c>IOException</c> or
        /// <c>UnauthorizedAccessException</c> (the stored file unreadable, the temp folder full
        /// or read-only) propagates: it says nothing about the point's content, and the gate
        /// reads it as a failed read, not as damage (<see cref="IsReadEnvironmentFailure"/>).
        /// </summary>
        internal static ConfigNode LoadStoredQuicksaveNode(string storedPath)
        {
            if (!RewindFileContainer.IsCompressedPath(storedPath))
                return ConfigNode.Load(storedPath);

            byte[] plain = RewindFileContainer.ReadPlainBytes(storedPath);
            string temp = Path.Combine(Path.GetTempPath(),
                "parsek-rewind-point-" + Guid.NewGuid().ToString("N") + ".sfs");
            try
            {
                if (WriteExpandedCopyForTesting != null)
                    WriteExpandedCopyForTesting(temp, plain);
                else
                    File.WriteAllBytes(temp, plain);
                return ConfigNode.Load(temp);
            }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception ex)
                {
                    ParsekLog.Warn("Rewind",
                        $"Expanded quicksave read temp not deleted '{temp}': {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Pure: true for an exception that a failed read or write of the file system raises
        /// (<c>IOException</c>, <c>UnauthorizedAccessException</c>), which leaves the point's
        /// content unjudged. A damaged container (<see cref="RewindFileDamagedException"/>) and
        /// anything a parse of the content throws are not in it.
        /// </summary>
        internal static bool IsReadEnvironmentFailure(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException;
        }
    }
}
