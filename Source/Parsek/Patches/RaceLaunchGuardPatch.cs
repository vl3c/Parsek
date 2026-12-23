using System.Collections.Generic;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// In a race save, refuses a new launch from a site the race does not use
    /// (<see cref="RaceLaunchRules"/>). Decompiled KSP 1.12.5: every new launch comes through
    /// <c>FlightDriver.StartWithNewLaunch</c>, the editor's (<c>EditorLogic.goForLaunch</c>) and the
    /// Space Center launch window's (<c>LaunchSiteFacility.launchVessel</c>), and both have released
    /// their input lock before they call it, so a refused launch leaves the player where they were.
    /// By <see cref="RaceGate.HasRaceMark"/>: it holds while Parsek is inert.
    /// </summary>
    [HarmonyPatch(typeof(FlightDriver), nameof(FlightDriver.StartWithNewLaunch))]
    internal static class RaceLaunchGuardPatch
    {
        private const string Tag = "Race";

        static bool Prefix(string launchSiteName)
        {
            return !RaceGate.HasRaceMark || Allow(RaceGate.CurrentLink, launchSiteName,
                LaunchSiteExclusionZones.IsMakingHistoryInstalled());
        }

        internal static bool Allow(RaceLink link, string siteName, bool makingHistory)
        {
            string reason;
            if (RaceLaunchRules.Decide(link.AlternateSites, makingHistory, siteName, out reason))
                return true;
            ParsekLog.Warn(Tag, "Launch rules: launch refused site=" + (siteName ?? "null") + " reason=" + reason
                + " alternateSites=" + link.AlternateSites);
            ParsekLog.ScreenMessage(RaceLaunchRules.RefusedMessage, 6f);
            return false;
        }
    }

    /// <summary>
    /// Takes the sites a race does not use out of the launch site list, by the same rule. Stock's
    /// <c>setupValidLaunchSites</c> fills the one list of the editor and of the Space Center launch
    /// window. Its option covers Making History's sites only: the ones to be found by a visit are
    /// added whatever the option says, and in a sandbox game without a visit.
    /// </summary>
    [HarmonyPatch(typeof(EditorDriver), "setupValidLaunchSites")]
    internal static class RaceLaunchSiteListPatch
    {
        static void Postfix()
        {
            if (RaceGate.HasRaceMark)
                Filter(RaceGate.CurrentLink, EditorDriver.ValidLaunchSites,
                    LaunchSiteExclusionZones.IsMakingHistoryInstalled());
        }

        internal static void Filter(RaceLink link, List<string> sites, bool makingHistory)
        {
            string reason;
            List<string> hidden = sites.FindAll(
                name => !RaceLaunchRules.Decide(link.AlternateSites, makingHistory, name, out reason));
            if (hidden.Count == 0)
                return;
            sites.RemoveAll(hidden.Contains);
            ParsekLog.Verbose("Race", "Launch rules: sites taken off the list=" + string.Join(",", hidden.ToArray())
                + " left=" + string.Join(",", sites.ToArray()));
        }
    }
}
