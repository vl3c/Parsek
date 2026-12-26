using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>What a new decision changed, by race mark: <see cref="RaceGate.Apply"/> returns it.</summary>
    internal enum RaceGateTransition
    {
        /// <summary>The same race mark as before, or no mark before and after.</summary>
        None = 0,
        /// <summary>From no race mark to one.</summary>
        Entered,
        /// <summary>From a race mark to none.</summary>
        LeftRace,
        /// <summary>From one race mark to another (another race, or another seat in it).</summary>
        Switched,
    }

    /// <summary>
    /// The race gate's two answers for one game, the mark behind them and the reason
    /// (design 7.1, 15.8). Immutable; built by <see cref="RaceGate.Decide"/> only.
    /// </summary>
    internal sealed class RaceGateDecision
    {
        /// <summary>The save has a readable race mark and a game mode Parsek runs in.</summary>
        internal readonly bool HasRaceMark;

        /// <summary><see cref="HasRaceMark"/>, and Parsek is not inert in the save.</summary>
        internal readonly bool IsRaceActive;

        /// <summary>The mark; null exactly when <see cref="HasRaceMark"/> is false.</summary>
        internal readonly RaceLink Link;

        internal readonly string Reason;

        internal RaceGateDecision(RaceLink link, bool parsekInert, string reason)
        {
            Link = link;
            HasRaceMark = link != null;
            IsRaceActive = link != null && !parsekInert;
            Reason = reason;
        }

        /// <summary><c>raceId/playerId/slot (reason)</c>, or <c>none (reason)</c>.</summary>
        public override string ToString()
        {
            if (Link == null)
                return "none (" + Reason + ")";
            return Link.RaceId + "/" + Link.PlayerId + "/"
                + Link.SiteSlot.ToString(CultureInfo.InvariantCulture) + " (" + Reason + ")";
        }
    }

    /// <summary>
    /// The one race gate (multiplayer design 7.1, 15.8; plan R1-04, R1-24). It gives two answers
    /// and there is no third:
    ///
    /// <para><see cref="HasRaceMark"/>: the save carries a race mark this build reads. It stays
    /// true while Parsek is inert in the save (teleport test mode, a load fault, a backup hold),
    /// because what the race fixed in the player's world must not move while Parsek is off: the
    /// sites, the content check, the launch rules, the held settings.</para>
    ///
    /// <para><see cref="IsRaceActive"/>: the same, and Parsek is running in the save. It drives
    /// what the race DOES: sharing, receiving, the board, the rivals and every race screen.</para>
    ///
    /// <para><c>GrepAuditTests.RaceGateReaders</c> lists every reader of either answer and why it
    /// asks that one.</para>
    ///
    /// <para>The gate parses the mark's node itself: <c>ParsekRaceScenario</c> reads no mark while
    /// Parsek is inert. The decision is made by <c>ParsekRaceBoot</c> at every scene request,
    /// before the scene is built, and again once the scene's game is loaded.</para>
    /// </summary>
    internal static class RaceGate
    {
        internal const string ReasonNoMark = "no-mark";
        internal const string ReasonInactiveMode = "inactive-mode";
        internal const string ReasonInert = "inert";
        internal const string ReasonLinkNewer = "link-newer";
        internal const string LinkInvalidPrefix = "link-invalid:";
        internal const string ReasonRace = "race";

        private static readonly RaceGateDecision NoMark = new RaceGateDecision(null, false, ReasonNoMark);

        private static RaceGateDecision current = NoMark;

        internal static bool HasRaceMark => current.HasRaceMark;

        internal static bool IsRaceActive => current.IsRaceActive;

        /// <summary>The race mark of the current game; null when <see cref="HasRaceMark"/> is false.</summary>
        internal static RaceLink CurrentLink => current.Link;

        /// <summary>Why the two answers are what they are: one of the reasons above.</summary>
        internal static string CurrentReason => current.Reason;

        /// <summary>
        /// Pure: the two answers for a game whose race scenario node is <paramref name="raceNode"/>
        /// (null when it has none). A mark that does not read (a newer build's, a damaged one) is
        /// not a race save here; its node is still kept verbatim by <c>ParsekRaceScenario</c>.
        /// </summary>
        internal static RaceGateDecision Decide(ConfigNode raceNode, bool activeGameMode, bool parsekInert)
        {
            if (raceNode == null)
                return NoMark;
            if (!activeGameMode)
                return new RaceGateDecision(null, parsekInert, ReasonInactiveMode);
            RaceLink link;
            string unreadable;
            if (!RaceLinkCodec.TryRead(raceNode, out link, out unreadable))
                return new RaceGateDecision(null, parsekInert,
                    unreadable == RaceLinkCodec.ReasonFormatNewer
                        ? ReasonLinkNewer
                        : LinkInvalidPrefix + unreadable);
            return new RaceGateDecision(link, parsekInert, parsekInert ? ReasonInert : ReasonRace);
        }

        /// <summary>
        /// Makes <paramref name="next"/> the current decision and returns what it changed;
        /// <paramref name="previous"/> is the decision it replaced. With <see cref="Clear"/> the
        /// only writer.
        /// </summary>
        internal static RaceGateTransition Apply(RaceGateDecision next, out RaceGateDecision previous)
        {
            previous = current;
            current = next ?? NoMark;
            if (!previous.HasRaceMark)
                return current.HasRaceMark ? RaceGateTransition.Entered : RaceGateTransition.None;
            if (!current.HasRaceMark)
                return RaceGateTransition.LeftRace;
            return SameLink(previous.Link, current.Link)
                ? RaceGateTransition.None
                : RaceGateTransition.Switched;
        }

        /// <summary>No game: both answers false. Returns <see cref="RaceGateTransition.LeftRace"/> when a race was left.</summary>
        internal static RaceGateTransition Clear(out RaceGateDecision previous)
        {
            return Apply(NoMark, out previous);
        }

        /// <summary>Pure: the same two answers for the same reason and the same mark.</summary>
        internal static bool SameDecision(RaceGateDecision a, RaceGateDecision b)
        {
            return a.IsRaceActive == b.IsRaceActive
                && a.Reason == b.Reason
                && SameLink(a.Link, b.Link);
        }

        /// <summary>
        /// Pure: the same mark, field by field. Of a mark only the site changes after its save is
        /// created, once and before the first launch; any other difference is another save's mark.
        /// </summary>
        internal static bool SameLink(RaceLink a, RaceLink b)
        {
            if (a == null || b == null)
                return a == null && b == null;
            return a.RaceLinkFormat == b.RaceLinkFormat
                && a.RaceId == b.RaceId
                && a.PlayerId == b.PlayerId
                && a.SiteSlot == b.SiteSlot
                && a.SiteTableId == b.SiteTableId
                && a.LadderId == b.LadderId
                && a.DateUnit == b.DateUnit
                && a.Calendar == b.Calendar
                && a.AlternateSites == b.AlternateSites
                && a.GameMode == b.GameMode
                && a.DifficultyDigest == b.DifficultyDigest
                && a.PartSets.SequenceEqual(b.PartSets)
                && a.ContentTableId == b.ContentTableId
                && a.AllowUnscoredPlay == b.AllowUnscoredPlay
                && a.AllowTeleportTest == b.AllowTeleportTest;
        }
    }
}
