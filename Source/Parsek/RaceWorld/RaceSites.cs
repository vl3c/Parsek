using System;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The one owner of what a race changes on Kerbin (multiplayer design 7.3, 15.7). Kerbin's
    /// objects live as long as the process and outlast every save, so this state does too:
    /// <c>ParsekRaceBoot</c> calls <see cref="Reconcile"/> at every scene request, before the next
    /// scene is built, and nothing else changes the sites. A scene that is already built cannot
    /// take a move (spike S4b: the camera stays behind), so there is no other moment for it.
    ///
    /// <para>Every race save has the flat ground of all sites, whoever plays it, and its working space
    /// center at the player's own. The scenery (R2-07) joins <see cref="RaceSitesSequence"/>.</para>
    ///
    /// <para>Two things wait for the scene (<see cref="RereadPlaces"/>, <see cref="LowerCamera"/>):
    /// the launch points do not exist between the request and the new scene, and the camera is the
    /// new scene's own.</para>
    /// </summary>
    internal static class RaceSites
    {
        private const string Tag = "RaceSites";

        // What stands on Kerbin now.
        private static SitesState applied = SitesState.Stock;

        private static readonly IRaceSitesWorld LiveWorld = new RaceSitesWorld();

        /// <summary>Test seam: replaces the live Kerbin.</summary>
        internal static IRaceSitesWorld WorldForTesting;

        private static IRaceSitesWorld World => WorldForTesting ?? LiveWorld;

        /// <summary>
        /// Brings the sites to <paramref name="wanted"/> for the scene about to be built and
        /// returns the decision. One line per scene request, and one for what was done; none while
        /// Kerbin is stock and stays so. A refusal changes nothing. Sites that cannot be set up
        /// leave stock Kerbin, and the next scene request tries again.
        /// </summary>
        internal static SitesDecision Reconcile(SitesState wanted, string scene)
        {
            SitesState before = applied;
            SitesDecision decision = RaceSitesPlan.Decide(before, wanted);
            if (before.IsStock && wanted.IsStock)
                return decision;
            string line = "Reconcile: scene=" + scene + " applied=" + before + " wanted=" + wanted
                + " action=" + decision.Action;
            if (decision.Action == SitesAction.Refuse)
            {
                ParsekLog.Warn(Tag, line + " reason=" + decision.Reason);
                return decision;
            }
            ParsekLog.Info(Tag, line);
            if (decision.Action == SitesAction.Nothing)
                return decision;

            Stopwatch watch = Stopwatch.StartNew();
            SitesOutcome outcome = RaceSitesSequence.Run(decision, World);
            applied = outcome.Standing;
            string took = watch.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture);
            if (outcome.FailedStep != null)
                ParsekLog.Warn(Tag, "Sites " + (wanted.IsStock ? "restore" : "apply") + " failed at step="
                    + outcome.FailedStep + ": " + outcome.Reason + "; standing=" + applied + " ms=" + took);
            else if (wanted.IsStock)
                ParsekLog.Info(Tag, "Sites restored to stock: scene=" + scene + " ms=" + took);
            else
                LogApplied(wanted, took);
            return decision;
        }

        private static void LogApplied(SitesState wanted, string took)
        {
            SiteRow home = SiteTable.Get(wanted.SiteTableId)[wanted.HomeSlot];
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Sites applied: table={0} home={1} lat={2:F4} lon={3:F4} height={4:F1} ms={5}",
                wanted.SiteTableId, home.Slot, home.CentreLatitude, home.CentreLongitude,
                home.GroundHeightMeters, took));
        }

        /// <summary>
        /// Once the scene's objects exist: stock's remembered places of a space center that moved,
        /// here or back, are read again.
        /// </summary>
        internal static void RereadPlaces(string scene)
        {
            try
            {
                World.RereadPlaces(scene);
            }
            catch (Exception e)
            {
                ParsekLog.Warn(Tag, "Places not read again: scene=" + scene + " "
                    + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>
        /// Asked in each Space Center scene until it answers true: the camera is down where it belongs.
        /// Stock hangs it a fixed height above the stock KSC's ground, counted from the space
        /// center itself, so at a higher site it counts the site's height twice.
        /// </summary>
        internal static bool LowerCamera()
        {
            double meters = applied.IsStock ? 0.0
                : SiteTable.Get(applied.SiteTableId)[applied.HomeSlot].HeightAboveStockMeters;
            return meters == 0.0 || World.LowerCamera(meters);
        }

        /// <summary>
        /// After the scene's game is loaded: warns when that game wants other sites than the ones
        /// its scene was built with, which means the scene request named the wrong game. The next
        /// scene request puts it right. A refused game already warned.
        /// </summary>
        internal static void CheckLoadedGame(SitesState wanted, string scene)
        {
            SitesAction due = RaceSitesPlan.Decide(applied, wanted).Action;
            if (due == SitesAction.Nothing || due == SitesAction.Refuse)
                return;
            ParsekLog.Warn(Tag, "Loaded game wants other sites: scene=" + scene + " applied=" + applied
                + " wanted=" + wanted + " due=" + due + " (at the next scene request)");
        }
    }
}
