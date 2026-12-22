namespace Parsek
{
    /// <summary>
    /// Whether this install can play a race (design 7.2). Create runs it over the race it is about to
    /// make and a joiner over the race they read, so both are held to one set of rules. A newer race
    /// format never gets here: <see cref="RaceManifestCodec"/> refuses to read it.
    /// </summary>
    internal static class RaceInstallCheck
    {
        /// <summary>Null when the race can be played here, else a <see cref="RaceSetupReasons"/> token.</summary>
        internal static string Check(RaceManifest race, bool hasMakingHistory)
        {
            string reason;
            if (!RaceCalendar.TryAcceptDateRule(race.DateUnit, race.Calendar, out reason))
                return reason;
            if (!RaceLadder.IsKnown(race.LadderId))
                return RaceSetupReasons.LadderUnknown;
            return race.AlternateSites && !hasMakingHistory ? RaceSetupReasons.MakingHistoryMissing : null;
        }
    }
}
