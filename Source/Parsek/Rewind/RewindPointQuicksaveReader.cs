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
        /// Loads a stored point quicksave as <c>ConfigNode.Load</c> loads a plain one. A plain
        /// file is loaded in place; a compressed one is verified in memory (throws
        /// <see cref="RewindFileDamagedException"/> on damage), its plain bytes written to a
        /// private file under the system temp folder (never the save folder, so neither the
        /// Load menu nor the file collector sees it), loaded with the same
        /// <c>ConfigNode.Load</c> and deleted. <c>ConfigNode.Parse</c> is not used: decompiled,
        /// it splits on <c>\n</c> and <c>\r</c> instead of reading lines and returns a node
        /// where <c>Load</c> returns null (design 13, P6).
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
    }
}
