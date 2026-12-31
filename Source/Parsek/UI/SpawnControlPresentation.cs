using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The candidate table's sort keys, one per sortable header: Craft, Dist, Speed, Spawns
    /// and Status. The Spawn date column shows the same moment as Spawns, so it is not a
    /// second sortable header.
    /// </summary>
    internal enum SpawnControlSortColumn
    {
        Name,
        Distance,
        RelativeSpeed,
        SpawnTime,
        Status
    }

    /// <summary>
    /// A row's one-word Status. Declaration order is the Status sort order: the rows a
    /// player can warp to first, then the ones that may still become warpable, then the
    /// ones that cannot.
    /// </summary>
    internal enum SpawnCandidateStatus
    {
        /// <summary>Inside both Warp gates, becomes real later. "Ready", green.</summary>
        Ready,
        /// <summary>Inside both gates, but leaves its orbit before it would spawn.
        /// "Leaves", the countdown amber.</summary>
        Leaves,
        /// <summary>Close enough but passing faster than the Warp speed. "Too fast".</summary>
        TooFast,
        /// <summary>Its departure is due now, or within the seconds its Warp would stop before it.
        /// "Leaving", orange.</summary>
        Leaving,
        /// <summary>Its spawn time is behind the clock. "Passed".</summary>
        Passed,
        /// <summary>Near enough to be listed, but farther than the Warp distance. "Too far".</summary>
        TooFar,
        /// <summary>It becomes real only after another ship's flight is done with it
        /// (<see cref="NeverRealReason.AfterAnotherFlight"/>), a moment Warp does not go to. "Later".</summary>
        Later,
        /// <summary>It never becomes a real vessel (<see cref="NeverRealReason"/>). "Never".</summary>
        Never
    }

    internal struct SpawnCandidateRowPresentation
    {
        internal SpawnCandidateStatus Status;

        /// <summary>The Status cell's one word.</summary>
        internal string StatusText;

        /// <summary>The Status cell's hover: why the row reads that word. A bare clause with
        /// no trailing period, the house why-disabled voice, because a greyed row's Warp
        /// button carries the same text.</summary>
        internal string StatusHover;

        /// <summary>The moment the row's Warp acts on (<see cref="SelectiveSpawnUI.EffectiveWarpUT"/>);
        /// the Spawns countdown and the Spawn date cells both show it.</summary>
        internal double EffectiveUT;

        /// <summary>The Spawn date cell: <see cref="EffectiveUT"/> as a calendar date.</summary>
        internal string DateText;

        internal string WarpButtonLabel;
        internal bool WarpButtonEnabled;

        /// <summary>What the live Warp button does, as its hover. Empty while the button
        /// is greyed (then <see cref="WarpButtonDisabledReason"/> speaks instead).</summary>
        internal string WarpButtonHover;

        /// <summary>
        /// Why the Warp button is greyed (the row's Status hover); empty when the button is
        /// live. Carried to the hover strip by <c>DisabledHoverEcho</c>.
        /// </summary>
        internal string WarpButtonDisabledReason;
        internal bool UsesDepartureWarp;

        /// <summary>True when distance and relative speed are both inside the Warp gates.
        /// Distinct from <see cref="WarpButtonEnabled"/>, which also needs the warp moment
        /// to be ahead of the clock.</summary>
        internal bool ConditionsMet;
    }

    /// <summary>
    /// Pure presentation rules for the Real Spawn Control window.
    /// Keeps sorting and per-row status decisions out of IMGUI draw code.
    /// </summary>
    internal static class SpawnControlPresentation
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The row button's label: one word, for both warp targets. What it
        /// jumps to is its hover.</summary>
        internal const string WarpButtonText = "Warp";

        internal const string StatusReadyText = "Ready";
        internal const string StatusLeavesText = "Leaves";
        internal const string StatusLeavingText = "Leaving";
        internal const string StatusPassedText = "Passed";
        internal const string StatusTooFastText = "Too fast";
        internal const string StatusTooFarText = "Too far";
        internal const string StatusLaterText = "Later";
        internal const string StatusNeverText = "Never";

        /// <summary>The Spawns and Spawn date cells of a craft that never becomes real.</summary>
        internal const string NoTimeText = "-";

        /// <summary>
        /// The sentence at the top of the window: what a Warp needs (owner, 2026-12-31: "explain
        /// inside it what conditions we need to be able to warp to its spawn").
        /// </summary>
        internal static string ConditionsText(double warpRadius, double maxRelativeSpeed)
        {
            return string.Format(IC,
                "To warp to a craft's spawn, come within {0:0} m of it and slow to under {1:0.#} m/s relative to it.",
                warpRadius, maxRelativeSpeed);
        }


        /// <summary>The Speed cell before a second position sample exists.</summary>
        internal const string NoSpeedText = "-";

        /// <summary>
        /// The window's first-open height for <paramref name="rowCount"/> rows: the chrome
        /// (title bar, conditions line, header row, hover strip, button row) plus one row height
        /// per candidate and the reason line every greyed row carries, floored at the window's
        /// minimum and capped so a long list opens scrolling rather than off screen. Row and
        /// chrome measured off the GUI tree dump of a one-row window (header row 31 px, one row
        /// 29 px plus its 4 px gap); the two text lines are one label line each.
        /// </summary>
        internal static float FirstOpenHeight(int rowCount)
        {
            const float ChromePx = 158f + 26f;
            const float RowPx = 33f + 24f;
            const float MaxPx = 400f;
            int rows = Math.Max(1, rowCount);
            float h = ChromePx + RowPx * rows;
            if (h < SpawnControlUI.MinWindowHeight) h = SpawnControlUI.MinWindowHeight;
            if (h > MaxPx) h = MaxPx;
            return h;
        }

        internal static List<NearbySpawnCandidate> SortCandidates(
            IReadOnlyList<NearbySpawnCandidate> candidates,
            SpawnControlSortColumn sortColumn,
            bool ascending,
            double currentUT,
            double proximityRadius,
            double maxRelativeSpeed)
        {
            var sorted = new List<NearbySpawnCandidate>();
            if (candidates == null)
                return sorted;

            for (int i = 0; i < candidates.Count; i++)
                sorted.Add(candidates[i]);

            sorted.Sort((a, b) => CompareCandidates(
                a, b, sortColumn, ascending, currentUT, proximityRadius, maxRelativeSpeed));
            return sorted;
        }

        /// <summary>
        /// Pure: the Status of one candidate. A craft that never becomes real reads so whatever
        /// the player does. Then the two proximity gates come before the
        /// clock, because they are the ones the player can still act on; a departure comes
        /// before a spawn, because a craft that leaves first never spawns here.
        /// </summary>
        internal static SpawnCandidateStatus ClassifyStatus(
            NearbySpawnCandidate candidate,
            double currentUT,
            double proximityRadius,
            double maxRelativeSpeed)
        {
            if (candidate.neverReal == NeverRealReason.AfterAnotherFlight)
                return SpawnCandidateStatus.Later;
            if (candidate.neverReal != NeverRealReason.None)
                return SpawnCandidateStatus.Never;
            if (candidate.distance > proximityRadius)
                return SpawnCandidateStatus.TooFar;
            if (!(candidate.relativeSpeed <= maxRelativeSpeed))
                return SpawnCandidateStatus.TooFast;
            if (candidate.willDepart)
                return IsLeavingNow(candidate.departureUT, currentUT)
                    ? SpawnCandidateStatus.Leaving
                    : SpawnCandidateStatus.Leaves;
            return candidate.endUT > currentUT
                ? SpawnCandidateStatus.Ready
                : SpawnCandidateStatus.Passed;
        }

        /// <summary>Pure: the departure is no farther off than where its Warp would end.</summary>
        internal static bool IsLeavingNow(double departureUT, double currentUT)
            => !(departureUT - RecordingStore.RewindToLaunchLeadTimeSeconds > currentUT);

        /// <summary>Pure: a row with no moment to warp to, so its two time cells read
        /// <see cref="NoTimeText"/>.</summary>
        internal static bool HasNoWarpMoment(SpawnCandidateStatus status)
            => status == SpawnCandidateStatus.Never || status == SpawnCandidateStatus.Later;

        internal static string StatusText(SpawnCandidateStatus status)
        {
            switch (status)
            {
                case SpawnCandidateStatus.Ready: return StatusReadyText;
                case SpawnCandidateStatus.Leaves: return StatusLeavesText;
                case SpawnCandidateStatus.Leaving: return StatusLeavingText;
                case SpawnCandidateStatus.Passed: return StatusPassedText;
                case SpawnCandidateStatus.TooFast: return StatusTooFastText;
                case SpawnCandidateStatus.Later: return StatusLaterText;
                case SpawnCandidateStatus.Never: return StatusNeverText;
                default: return StatusTooFarText;
            }
        }

        /// <summary>
        /// Pure: build per-row presentation. <paramref name="formatDate"/> turns a UT into
        /// the house calendar date (the window passes <c>KSPUtil.PrintDateCompact</c>); a
        /// null formatter prints the raw UT, for headless callers.
        /// </summary>
        internal static SpawnCandidateRowPresentation BuildRowPresentation(
            NearbySpawnCandidate candidate,
            double currentUT,
            double proximityRadius,
            double maxRelativeSpeed,
            Func<double, string> formatDate)
        {
            SpawnCandidateStatus status = ClassifyStatus(
                candidate, currentUT, proximityRadius, maxRelativeSpeed);
            double effectiveUT = SelectiveSpawnUI.EffectiveWarpUT(candidate);
            string date = HasNoWarpMoment(status)
                ? NoTimeText
                : FormatDate(effectiveUT, formatDate);
            string name = candidate.vesselName ?? string.Empty;
            string destination = SelectiveSpawnUI.FormatDepartureDestination(
                candidate.departureKind, candidate.destination);
            // " for Mun", or nothing when the departure has no known destination.
            string destinationClause = string.IsNullOrEmpty(destination)
                ? string.Empty
                : " " + destination;

            string statusHover;
            string warpHover = string.Empty;
            string moveRefusalReason = null;
            bool enabled;
            switch (status)
            {
                case SpawnCandidateStatus.Ready:
                    statusHover = string.Format(IC,
                        "Close and slow enough to warp; it becomes real on {0}", date);
                    warpHover = string.Format(IC,
                        "Warps to {0}, when {1} becomes real.", date, name);
                    moveRefusalReason = MoveRefusalReason(candidate.moveRefusal, name);
                    enabled = moveRefusalReason == null;
                    break;
                case SpawnCandidateStatus.Leaves:
                    statusHover = string.Format(IC,
                        "Leaves this orbit on {0}{1}; it does not spawn here",
                        date, destinationClause);
                    warpHover = FormatLeavesWarpHover(name, date);
                    moveRefusalReason = MoveRefusalReason(candidate.moveRefusal, name);
                    enabled = moveRefusalReason == null;
                    break;
                case SpawnCandidateStatus.Leaving:
                    statusHover = string.Format(IC,
                        "Leaving this orbit now{0}; it does not spawn here", destinationClause);
                    enabled = false;
                    break;
                case SpawnCandidateStatus.Passed:
                    statusHover = string.Format(IC,
                        "Its spawn time, {0}, has passed", date);
                    enabled = false;
                    break;
                case SpawnCandidateStatus.Later:
                case SpawnCandidateStatus.Never:
                    statusHover = NeverRealReasonText(candidate.neverReal);
                    enabled = false;
                    break;
                case SpawnCandidateStatus.TooFast:
                    statusHover = TooFastReason(candidate.relativeSpeed, maxRelativeSpeed);
                    enabled = false;
                    break;
                default:
                    statusHover = TooFarReason(candidate.distance, proximityRadius);
                    enabled = false;
                    break;
            }

            return new SpawnCandidateRowPresentation
            {
                Status = status,
                StatusText = StatusText(status),
                StatusHover = statusHover,
                EffectiveUT = effectiveUT,
                DateText = date,
                WarpButtonLabel = WarpButtonText,
                WarpButtonEnabled = enabled,
                WarpButtonHover = warpHover,
                WarpButtonDisabledReason = enabled ? string.Empty : (moveRefusalReason ?? statusHover),
                UsesDepartureWarp = candidate.willDepart,
                ConditionsMet = candidate.distance <= proximityRadius
                    && candidate.relativeSpeed <= maxRelativeSpeed
            };
        }

        /// <summary>
        /// Pure: the line under a row whose Warp is live but does not go to the spawn (owner,
        /// 2026-12-31: the player has to follow the craft); null for every other row.
        /// </summary>
        internal static string FollowLine(SpawnCandidateRowPresentation row, NearbySpawnCandidate candidate)
        {
            if (!row.WarpButtonEnabled || !row.UsesDepartureWarp)
                return null;
            string destination = SelectiveSpawnUI.FormatDepartureDestination(
                candidate.departureKind, candidate.destination);
            return string.Format(IC, "Warp goes to its departure{0}; follow it there to warp to its spawn",
                string.IsNullOrEmpty(destination) ? string.Empty : " " + destination);
        }

        /// <summary>
        /// Pure: the Warp hover of a craft that leaves its orbit before it would spawn. The
        /// button jumps to just before the departure, and the craft does not spawn here.
        /// </summary>
        internal static string FormatLeavesWarpHover(string vesselName, string date)
        {
            return string.Format(IC,
                "Warps to just before {0} leaves orbit on {1}; it does not spawn here.",
                vesselName, date);
        }

        /// <summary>
        /// Pure: the hover of a live Warp button whose jump loses other ships
        /// (<paramref name="losses"/>, <see cref="TimeJumpManager.BuildLossHover"/>). The window
        /// asks no question before a jump, so the losses take the place of the craft's name, which
        /// the row shows; with none it is the row's own hover.
        /// </summary>
        internal static string WarpHoverWithLosses(SpawnCandidateRowPresentation row, string losses)
        {
            if (string.IsNullOrEmpty(losses) || !row.WarpButtonEnabled)
                return row.WarpButtonHover;
            return string.Format(IC,
                row.UsesDepartureWarp ? "Warps to just before {0}. {1}." : "Warps to {0}. {1}.",
                row.DateText, losses);
        }

        /// <summary>
        /// Pure: why a Leaves or Ready Warp cannot move the player's group beside the ghost
        /// (design 4.3), or null when it can. The design table's wording, in the strip's voice
        /// (no trailing period).
        /// </summary>
        internal static string MoveRefusalReason(MoveRefusal refusal, string vesselName)
        {
            string name = vesselName ?? string.Empty;
            switch (refusal)
            {
                case MoveRefusal.None:
                    return null;
                case MoveRefusal.Atmosphere:
                    return "Can't warp here: inside the atmosphere";
                case MoveRefusal.BodyChange:
                    return string.Format(IC, "Can't warp: {0} changes orbit body first", name);
                case MoveRefusal.Lands:
                    return string.Format(IC, "Can't warp: {0} lands before it becomes real", name);
                case MoveRefusal.OtherOrbit:
                    return string.Format(IC, "Can't warp: {0} moves to another orbit first", name);
                case MoveRefusal.DestinationTaken:
                    return string.Format(IC, "Can't warp: the spot beside {0} is taken then", name);
                case MoveRefusal.ElsewhereThen:
                    return string.Format(IC, "Can't warp: {0} is somewhere else when it becomes real", name);
                default:
                    return string.Format(IC, "Can't warp: {0} is not on an orbit you can follow", name);
            }
        }

        /// <summary>
        /// Pure: why a craft never becomes real, or null when it does. The strip's voice (a bare
        /// clause, no trailing period), shown under the row and on its hovers.
        /// </summary>
        internal static string NeverRealReasonText(NeverRealReason reason)
        {
            switch (reason)
            {
                case NeverRealReason.None:
                    return null;
                case NeverRealReason.Replay:
                    return "A replay of a looped mission or supply route never becomes real";
                case NeverRealReason.Recovered:
                    return "It is recovered later, so it never becomes real";
                case NeverRealReason.Lost:
                    return "It is lost later, so it never becomes real";
                case NeverRealReason.JoinsAnotherShip:
                    return "It joins another ship later, so it never becomes real on its own";
                case NeverRealReason.AfterAnotherFlight:
                    return "Another ship's flight reaches it first; it becomes real after that";
                case NeverRealReason.MissingParts:
                    return "It needs parts this game does not have";
                default:
                    return "Its recorded flight leaves no ship to make real";
            }
        }

        /// <summary>Pure: the Too fast reason, naming the gate and the measured speed. Near the gate the
        /// speed prints two decimals, so 1.04 m/s never reads as the limit itself.</summary>
        internal static string TooFastReason(double relativeSpeed, double maxRelativeSpeed)
        {
            if (double.IsInfinity(relativeSpeed) || double.IsNaN(relativeSpeed))
                return string.Format(IC,
                    "Warp needs less than {0:0.#} m/s relative speed; its speed is not measured yet",
                    maxRelativeSpeed);
            return string.Format(IC,
                "Warp needs less than {0:0.#} m/s relative speed; it is passing at {1}",
                maxRelativeSpeed,
                relativeSpeed < 2.0
                    ? string.Format(IC, "{0:F2} m/s", relativeSpeed)
                    : FormatRelativeSpeed(relativeSpeed, IC));
        }

        /// <summary>Pure: the Too far reason, naming the radius and the distance (rounded up, so
        /// 100.3 m never reads as the limit itself).</summary>
        internal static string TooFarReason(double distance, double proximityRadius)
        {
            return string.Format(IC,
                "Warp needs you within {0:F0} m; it is {1:F0} m away",
                proximityRadius, Math.Ceiling(distance));
        }

        /// <summary>
        /// Pure: format distance for display, a space before the unit like the Speed cell
        /// ("129 m").
        /// </summary>
        internal static string FormatDistance(double distance, IFormatProvider culture)
        {
            return string.Format(culture, "{0:F0} m", distance);
        }

        /// <summary>
        /// Pure: format relative speed for display. Returns <see cref="NoSpeedText"/> when
        /// the speed has not yet been sampled (PositiveInfinity sentinel set by the
        /// proximity scan on first sighting). Below 10 m/s prints one decimal so the
        /// display matches the m/s gate granularity.
        /// </summary>
        internal static string FormatRelativeSpeed(double relativeSpeed, IFormatProvider culture)
        {
            if (double.IsInfinity(relativeSpeed) || double.IsNaN(relativeSpeed))
                return NoSpeedText;
            string fmt = relativeSpeed < 10.0 ? "{0:F1} m/s" : "{0:F0} m/s";
            return string.Format(culture, fmt, relativeSpeed);
        }

        private static string FormatDate(double ut, Func<double, string> formatDate)
        {
            if (formatDate != null)
            {
                string text = formatDate(ut);
                if (!string.IsNullOrEmpty(text))
                    return text;
            }
            return string.Format(IC, "UT {0:F0}", ut);
        }

        private static int CompareCandidates(
            NearbySpawnCandidate a,
            NearbySpawnCandidate b,
            SpawnControlSortColumn sortColumn,
            bool ascending,
            double currentUT,
            double proximityRadius,
            double maxRelativeSpeed)
        {
            int comparison;
            switch (sortColumn)
            {
                case SpawnControlSortColumn.Name:
                    comparison = string.Compare(
                        a.vesselName,
                        b.vesselName,
                        StringComparison.OrdinalIgnoreCase);
                    break;

                case SpawnControlSortColumn.SpawnTime:
                    comparison = SelectiveSpawnUI.EffectiveWarpUT(a)
                        .CompareTo(SelectiveSpawnUI.EffectiveWarpUT(b));
                    break;

                case SpawnControlSortColumn.RelativeSpeed:
                    comparison = a.relativeSpeed.CompareTo(b.relativeSpeed);
                    break;

                case SpawnControlSortColumn.Status:
                    comparison = ((int)ClassifyStatus(a, currentUT, proximityRadius, maxRelativeSpeed))
                        .CompareTo((int)ClassifyStatus(b, currentUT, proximityRadius, maxRelativeSpeed));
                    // Within one Status, soonest first, so the top row is the next to act.
                    if (comparison == 0)
                        comparison = SelectiveSpawnUI.EffectiveWarpUT(a)
                            .CompareTo(SelectiveSpawnUI.EffectiveWarpUT(b));
                    break;

                default:
                    comparison = a.distance.CompareTo(b.distance);
                    break;
            }

            return ascending ? comparison : -comparison;
        }
    }
}
