using System;

namespace Parsek
{
    /// <summary>
    /// Whether this install can play a race (design 7.2). Create runs it over the race it is about to
    /// make and a joiner over the race they read, so both are held to one set of rules. A newer race
    /// format never gets here: <see cref="RaceManifestCodec"/> refuses to read it.
    /// </summary>
    internal static class RaceInstallCheck
    {
        /// <summary>
        /// Null when the race can be played here, else a <see cref="RaceSetupReasons"/> token. The table of a game
        /// with gameplay mods must have been given to <see cref="RaceContentTables.AddGame"/>. What the install itself
        /// may differ in is <see cref="RaceContentCheck"/>'s.
        /// </summary>
        internal static string Check(RaceManifest race, RaceInstall install)
        {
            string reason;
            string[] sets;
            if (!RaceCalendar.TryAcceptDateRule(race.DateUnit, race.Calendar, out reason))
                return reason;
            // A newer Parsek's race: this build has no such ladder, site table, content table or part set to play it by.
            if (!RaceLadder.IsKnown(race.LadderId))
                return RaceSetupReasons.LadderUnknown;
            if (race.SiteTableId != RaceFormat.SiteTableKerbinEquator1)
                return RaceSetupReasons.SiteTableUnknown;
            // A race made before the first table names none.
            if (race.ContentTableId != null && !RaceContentTables.IsKnown(race.ContentTableId))
                return RaceSetupReasons.ContentTableUnknown;
            if (!RacePartSets.TryOrder(race.PartSets, out sets))
                return RaceSetupReasons.PartSetUnknown;
            if (race.AlternateSites && Array.IndexOf(install.PartSets, RacePartSets.MakingHistory) < 0)
                return RaceSetupReasons.MakingHistoryMissing;
            return install.KerbinDifference == null ? null
                : RaceSetupReasons.With(RaceSetupReasons.KerbinChanged, install.KerbinDifference);
        }
    }
}
