using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One kind of per-row log line of a list's draw. The first draw of a long list meets every row,
    /// at once or 16 a pass (<see cref="VisibleRowWindow.ReadPerPass"/>), and one line each is hundreds
    /// of file writes while the window opens: a run of passes that ask writes the first
    /// <see cref="PerRun"/>, and one line with the number of the rest when it is over.
    /// </summary>
    internal sealed class FirstDrawLines
    {
        internal const int PerRun = 20;

        /// <summary>Passes in a row that asked for no line, after which a run is over. More than one, because
        /// a list is read on Layout only and other passes come between.</summary>
        internal const int QuietPasses = 10;

        private readonly string kind;
        private int asked;
        private int askedBefore;
        private int quiet;

        internal FirstDrawLines(string kind)
        {
            this.kind = kind;
        }

        /// <summary>Whether the caller writes its line; a refused one is counted.</summary>
        internal bool Print() => asked++ < PerRun;

        /// <summary>At the end of the pass.</summary>
        internal void EndPass()
        {
            quiet = asked == askedBefore ? quiet + 1 : 0;
            askedBefore = asked;
            if (quiet < QuietPasses)
                return;
            if (asked > PerRun)
                ParsekLog.Verbose("UI", "Recordings rows: "
                    + (asked - PerRun).ToString(CultureInfo.InvariantCulture)
                    + " more lines of the first draw not written (" + kind + ")");
            asked = askedBefore = quiet = 0;
        }
    }
}
