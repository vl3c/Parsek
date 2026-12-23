namespace Parsek
{
    /// <summary>
    /// Whether this session records the facts only a race reads: which tools a flight used, and what
    /// happened to a vessel outside its recording (multiplayer design 7.12, plan R3E-06). The capture
    /// sites are ordinary Parsek code and ask <see cref="Armed"/>, so a single-player save records
    /// none of them and no base module names the race.
    ///
    /// <para>The race host arms it once a race save is loaded and Parsek runs in it; the save-scoped
    /// reset of every Cold load disarms it.</para>
    /// </summary>
    internal static class FactCapture
    {
        internal const string Tag = "FactCapture";

        /// <summary>False until <see cref="ArmForLoadedSave"/> says otherwise, its only writer.</summary>
        internal static bool Armed { get; private set; }

        /// <summary>
        /// Sets the switch for the save now loaded. Safe to repeat: only a change is logged.
        /// </summary>
        internal static void ArmForLoadedSave(bool raceSave, string reason)
        {
            if (Armed == raceSave)
                return;
            Armed = raceSave;
            ParsekLog.Info(Tag, (raceSave ? "Armed" : "Disarmed") + ": reason=" + (reason ?? "unspecified"));
        }
    }
}
