namespace Parsek
{
    /// <summary>
    /// The one owner of what a race changes on Kerbin (multiplayer design 7.3, 15.7). Kerbin's
    /// objects live as long as the process and outlast every save, so this state does too:
    /// <c>ParsekRaceBoot</c> calls <see cref="Reconcile"/> at every scene request, before the next
    /// scene is built, and nothing else changes the sites. A scene that is already built cannot
    /// take a move (spike S4b: the camera stays behind), so there is no other moment for it.
    ///
    /// <para>Nothing on Kerbin moves yet: a decision is recorded and logged with
    /// <c>executed=False</c>. The terrain patches (R2-03), the move (R2-04) and the scenery (R2-07)
    /// run here.</para>
    /// </summary>
    internal static class RaceSites
    {
        private const string Tag = "RaceSites";

        // The state the last decision asked for. Once the steps run, it is what they built.
        private static SitesState applied = SitesState.Stock;

        /// <summary>
        /// Brings the sites to <paramref name="wanted"/> for the scene about to be built and
        /// returns the decision. One line per scene request, none while Kerbin is stock and stays
        /// so. A refusal changes nothing.
        /// </summary>
        internal static SitesDecision Reconcile(SitesState wanted, string scene)
        {
            SitesState before = applied;
            SitesDecision decision = RaceSitesPlan.Decide(before, wanted);
            applied = decision.Result;
            if (before.IsStock && wanted.IsStock)
                return decision;
            string line = "Reconcile: scene=" + scene + " applied=" + before + " wanted=" + wanted
                + " action=" + decision.Action;
            if (decision.Action == SitesAction.Refuse)
                ParsekLog.Warn(Tag, line + " reason=" + decision.Reason);
            else if (decision.Action == SitesAction.Nothing)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Info(Tag, line + " executed=False");
            return decision;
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
