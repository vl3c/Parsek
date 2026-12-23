using System;

namespace Parsek
{
    /// <summary>
    /// Which launch sites a race lets a player use (design 7.3, plan R2-08): the launch pad and the
    /// runway of their own space center, which keep their stock names wherever it stands, and Making
    /// History's four when the race was created with them. Never a site stock offers only after a visit
    /// (the cove, the crater, the glacier lake and Mahi Mahi): it would favor whoever lives nearest. Never
    /// one another mod adds: the other players may not have it.
    /// </summary>
    internal static class RaceLaunchRules
    {
        internal const string ReasonHome = "home";
        internal const string ReasonAlternate = "alternate";
        internal const string ReasonAlternateOff = "alternate-off";
        internal const string ReasonExpansionMissing = "expansion-missing";
        internal const string ReasonUnknownSite = "unknown-site";

        internal const string RefusedMessage = "Not launched: this race does not use that launch site";
        internal const string OptionTooltip = "Locked for this race: it was created without the other launch sites.";

        /// <summary>
        /// The sites of Making History's own bundle, as they are named in <c>PSystemSetup.LaunchSites</c>
        /// (RACE-0 read them in the game, run 2026-11-17_0035).
        /// </summary>
        internal static readonly string[] AlternateSiteNames =
        {
            "Desert_Launch_Site", "Desert_Airfield", "Woomerang_Launch_Site", "Island_Airfield",
        };

        /// <summary>
        /// Whether the race holds the game's "Allow Other Launch Sites" option off: the one answer
        /// behind the option's value and its grey switch.
        /// </summary>
        internal static bool AlternateSitesBlocked(RaceLink link)
        {
            return link != null && !link.AlternateSites;
        }

        /// <summary>
        /// Whether a new launch from the site named <paramref name="siteName"/> may start, and whether
        /// stock's lists may offer it.
        /// </summary>
        internal static bool Decide(bool alternateSites, bool makingHistoryInstalled, string siteName, out string reason)
        {
            if (siteName == "LaunchPad" || siteName == "Runway")
                reason = ReasonHome;
            else if (Array.IndexOf(AlternateSiteNames, siteName) < 0)
                reason = ReasonUnknownSite;
            else
                reason = !alternateSites ? ReasonAlternateOff
                    : makingHistoryInstalled ? ReasonAlternate : ReasonExpansionMissing;
            return reason == ReasonHome || reason == ReasonAlternate;
        }
    }
}
