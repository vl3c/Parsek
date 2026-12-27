using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One kind of per-row log line of a list's draw. The first draw of a long list meets every
    /// row at once, and one line each is hundreds of file writes in the frame that opens the
    /// window: a pass writes the first <see cref="PerPass"/> and one line with the number of the
    /// rest.
    /// </summary>
    internal sealed class FirstDrawLines
    {
        internal const int PerPass = 20;

        private readonly string kind;
        private int asked;

        internal FirstDrawLines(string kind)
        {
            this.kind = kind;
        }

        /// <summary>Whether the caller writes its line; a refused one is counted.</summary>
        internal bool Print() => asked++ < PerPass;

        /// <summary>At the end of the pass.</summary>
        internal void EndPass()
        {
            if (asked > PerPass)
                ParsekLog.Verbose("UI", "Recordings rows: "
                    + (asked - PerPass).ToString(CultureInfo.InvariantCulture)
                    + " more lines of this pass not written (" + kind + ")");
            asked = 0;
        }
    }
}
