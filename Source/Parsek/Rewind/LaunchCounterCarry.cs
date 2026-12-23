using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Keeps stock's launch counter (<c>Game.launchID</c>, saved with the game) from going back
    /// over Parsek's own time travel. Stock stamps the counter on every part at a launch and
    /// raises it; a contract that asks for a new station, base or satellite notes it at the
    /// accept and counts a ship as new when every part's number is at least that. A Rewind to
    /// Launch (Warp to game start and the start of a Mission Rewatch included), a Re-Fly start
    /// and a Discard Re-fly land in an older save, while the timeline brings back the contracts
    /// and ships whose numbers were given out after it: with the save's lower counter the next
    /// ship would read as launched before such a contract. Every other load keeps the save's own
    /// counter, as stock does. F9, the Load menu and the return from a Mission Rewatch restore
    /// Parsek's data from the same save, so no higher number comes back; a stock revert gives
    /// the reverted launch's number to the next launch.
    /// </summary>
    internal static class LaunchCounterCarry
    {
        internal const string Tag = "Rewind";

        /// <summary>
        /// Raises <paramref name="loaded"/>'s launch counter to that of <paramref name="before"/>,
        /// the game being left, when it is lower. Called after the load and before the loaded game
        /// is written, started or made the current one.
        /// </summary>
        internal static void KeepHigher(Game loaded, Game before, string label)
        {
            if (loaded == null || before == null)
                return;
            uint saved = loaded.launchID;
            if (before.launchID > saved)
                loaded.launchID = before.launchID;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "{0}: launch counter save={1} before={2} now={3}",
                label, saved, before.launchID, loaded.launchID));
        }
    }
}
